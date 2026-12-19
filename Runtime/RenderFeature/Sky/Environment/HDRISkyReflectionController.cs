using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace EAStudio.Core.RenderFeature.Sky
{
    public enum SkyReflectionMode { Off, OnChanged, Realtime }

    /// <summary>Owns the optional sky-only default reflection and restores it when released.</summary>
    public sealed class HDRISkyReflectionController : IDisposable
    {
        private ReflectionProbe m_Probe;
        private Material m_Snapshot;
        private RenderTexture m_Published;
        private RenderTexture m_Pending;
        private Texture m_OriginalTexture;
        private DefaultReflectionMode m_OriginalMode;
        private bool m_OwnsSettings;
        private int m_RenderId = -1;
        private int m_CaptureHash;
        private int m_PublishedHash;
        private double m_NextUpdate;
        private Material m_PreviousSkybox;
        private Camera m_CaptureCamera;
        private static Camera s_RenderingCamera;
#if UNITY_6000_7_OR_NEWER
        [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
        private static int s_NextProbeIndex;
        private bool m_Warned;

        public Texture ReflectionTexture => m_Published;
        public bool IsCapturing => m_RenderId >= 0;
        public static bool IsCaptureCamera(Camera camera) => camera != null && camera == s_RenderingCamera;

        public void Update(Material sky, int stateHash, SkyReflectionMode mode, int resolution,
            float interval, double time)
        {
            if (mode == SkyReflectionMode.Off || sky == null || !QualitySettings.realtimeReflectionProbes)
            {
                Dispose();
                return;
            }

            resolution = Mathf.Clamp(Mathf.ClosestPowerOfTwo(resolution), 16, 512);
            if (m_Probe == null)
            {
                CreateProbe();
                // Native probe registration completes on a subsequent editor/player update.
                return;
            }

            if (IsCapturing)
            {
                if (!m_Probe.IsFinishedRendering(m_RenderId))
                    return;

                m_RenderId = -1;
                var previous = m_Published;
                m_Published = m_Pending;
                m_Pending = previous;
                m_PublishedHash = m_CaptureHash;
                // URP 6.3 caches reflection atlas contents by update count (UUM-129405).
                m_Published.IncrementUpdateCount();
            }

            if (time < m_NextUpdate || (mode == SkyReflectionMode.OnChanged &&
                m_Published != null && stateHash == m_PublishedHash && m_Published.width == resolution))
                return;

            if (m_Pending == null || m_Pending.width != resolution)
            {
                CoreUtils.Destroy(m_Pending);
                m_Pending = new RenderTexture(resolution, resolution, 0, RenderTextureFormat.ARGBHalf)
                {
                    name = "HDRI Sky Reflection",
                    hideFlags = HideFlags.HideAndDontSave,
                    dimension = TextureDimension.Cube,
                    useMipMap = true,
                    autoGenerateMips = false,
                    filterMode = FilterMode.Trilinear
                };
                if (!m_Pending.Create())
                {
                    WarnOnce("Could not allocate the HDR reflection cubemap.");
                    m_NextUpdate = time + Math.Max(1, interval);
                    return;
                }
            }

            if (m_Snapshot == null || m_Snapshot.shader != sky.shader)
            {
                CoreUtils.Destroy(m_Snapshot);
                m_Snapshot = new Material(sky) { hideFlags = HideFlags.HideAndDontSave };
            }
            else
                m_Snapshot.CopyPropertiesFromMaterial(sky);

            // Camera-space clouds cannot be reused as a directional environment map.
            m_Snapshot.SetFloat("_HasClouds", 0f);
            m_Probe.resolution = resolution;
            m_CaptureHash = stateHash;
            m_RenderId = m_Probe.RenderProbe(m_Pending);
            if (m_RenderId < 0 && m_NextUpdate > 0)
                WarnOnce("Unity could not schedule the HDRI reflection capture. Check realtime reflection support and the active scene.");
            m_NextUpdate = time + Math.Max(0.1, interval);
        }

        private void CreateProbe()
        {
            var owner = new GameObject("HDRI Sky Reflection Capture") { hideFlags = HideFlags.HideAndDontSave };
            // A remote, tiny influence volume keeps the capture probe out of scene lighting.
            // The per-instance position also identifies its native camera, for which Unity exposes no owner API.
            owner.transform.position = new Vector3(++s_NextProbeIndex, -1000000f, -1000000f);
            m_Probe = owner.AddComponent<ReflectionProbe>();
            m_Probe.mode = ReflectionProbeMode.Realtime;
            m_Probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            m_Probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.AllFacesAtOnce;
            m_Probe.clearFlags = ReflectionProbeClearFlags.Skybox;
            m_Probe.cullingMask = 0;
            m_Probe.size = Vector3.one * 0.01f;
            m_Probe.blendDistance = 0f;
            m_Probe.hdr = true;
            m_Probe.shadowDistance = 0f;
            m_Probe.nearClipPlane = 0.1f;
            m_Probe.farClipPlane = 1f;
            RenderPipelineManager.beginCameraRendering += BeginCapture;
            RenderPipelineManager.endCameraRendering += EndCapture;
            RenderPipelineManager.beginContextRendering += BindReflection;
            RenderPipelineManager.endContextRendering += UnbindReflection;
            SceneManager.activeSceneChanged += ActiveSceneChanged;
#if UNITY_EDITOR
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += Dispose;
            UnityEditor.EditorApplication.playModeStateChanged += PlayModeChanged;
#endif
        }

        private void BindReflection(ScriptableRenderContext context, List<Camera> cameras)
        {
            if (m_Published == null || m_OwnsSettings)
                return;
            m_OriginalTexture = RenderSettings.customReflectionTexture;
            m_OriginalMode = RenderSettings.defaultReflectionMode;
            m_OwnsSettings = true;
            RenderSettings.customReflectionTexture = m_Published;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
        }

        private void UnbindReflection(ScriptableRenderContext context, List<Camera> cameras) => RestoreReflection();

        private void RestoreReflection()
        {
            if (m_OwnsSettings && RenderSettings.customReflectionTexture == m_Published)
            {
                RenderSettings.customReflectionTexture = m_OriginalTexture;
                if (RenderSettings.defaultReflectionMode == DefaultReflectionMode.Custom)
                    RenderSettings.defaultReflectionMode = m_OriginalMode;
            }
            m_OwnsSettings = false;
            m_OriginalTexture = null;
        }

        private void WarnOnce(string message)
        {
            if (m_Warned)
                return;
            m_Warned = true;
            Debug.LogWarning("[EAStudio Sky] " + message);
        }

        private void BeginCapture(ScriptableRenderContext context, Camera camera)
        {
            if (!IsCapturing || camera.cameraType != CameraType.Reflection || camera.cullingMask != 0 ||
                camera.transform.position != m_Probe.transform.position)
                return;

            m_CaptureCamera = camera;
            s_RenderingCamera = camera;
            m_PreviousSkybox = RenderSettings.skybox;
            RenderSettings.skybox = m_Snapshot;
        }

        private void EndCapture(ScriptableRenderContext context, Camera camera)
        {
            if (camera == m_CaptureCamera)
                RestoreCaptureSkybox();
        }

        private void RestoreCaptureSkybox()
        {
            if (m_CaptureCamera == null)
                return;
            if (RenderSettings.skybox == m_Snapshot)
                RenderSettings.skybox = m_PreviousSkybox;
            s_RenderingCamera = null;
            m_CaptureCamera = null;
            m_PreviousSkybox = null;
        }

        private void ActiveSceneChanged(Scene previous, Scene next)
        {
            // The render-context scope has already restored the previous scene before normal scene transitions.
            m_OwnsSettings = false;
            Dispose();
        }

#if UNITY_EDITOR
        private void PlayModeChanged(UnityEditor.PlayModeStateChange state)
        {
            if (state == UnityEditor.PlayModeStateChange.ExitingEditMode ||
                state == UnityEditor.PlayModeStateChange.ExitingPlayMode)
                Dispose();
        }
#endif

        public void Dispose()
        {
            RestoreCaptureSkybox();
            RenderPipelineManager.beginCameraRendering -= BeginCapture;
            RenderPipelineManager.endCameraRendering -= EndCapture;
            RenderPipelineManager.beginContextRendering -= BindReflection;
            RenderPipelineManager.endContextRendering -= UnbindReflection;
            SceneManager.activeSceneChanged -= ActiveSceneChanged;
#if UNITY_EDITOR
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= Dispose;
            UnityEditor.EditorApplication.playModeStateChanged -= PlayModeChanged;
#endif
            RestoreReflection();
            if (m_Probe != null)
                CoreUtils.Destroy(m_Probe.gameObject);
            CoreUtils.Destroy(m_Published);
            CoreUtils.Destroy(m_Pending);
            CoreUtils.Destroy(m_Snapshot);
            m_Probe = null;
            m_Published = null;
            m_Pending = null;
            m_Snapshot = null;
            m_OriginalTexture = null;
            m_OwnsSettings = false;
            m_RenderId = -1;
            m_NextUpdate = 0;
            m_Warned = false;
        }
    }
}

using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace EAStudio.Core.RenderFeature.Sky
{
    public enum SkyType
    {
        None = 0,
        HDRI = 1,
        Procedural = 2
    }

    public enum SkyAmbientMode
    {
        /// <summary>Use the currently displayed sky and refresh the ambient probe when sky state changes.</summary>
        Dynamic = 0,
        /// <summary>Keep the current probe until the evaluated sky state changes.</summary>
        Static = 1,
        Off = 2
    }

    public enum CloudType
    {
        None = 0,
        CloudLayer = 1,

        // Kept for serialized profile compatibility. It is intentionally not exposed by the editor.
        [Obsolete("Volumetric clouds are represented by the Volumetric Clouds placeholder component.")]
        Volumetric = 2
    }

    [Serializable]
    public sealed class SkyTypeParameter : VolumeParameter<SkyType>
    {
        public SkyTypeParameter(SkyType value, bool overrideState = false) : base(value, overrideState) { }
    }

    [Serializable]
    public sealed class SkyAmbientModeParameter : VolumeParameter<SkyAmbientMode>
    {
        public SkyAmbientModeParameter(SkyAmbientMode value, bool overrideState = false) : base(value, overrideState) { }
    }

    [Serializable]
    public sealed class CloudTypeParameter : VolumeParameter<CloudType>
    {
        public CloudTypeParameter(CloudType value, bool overrideState = false) : base(value, overrideState) { }
    }

    [Serializable, VolumeComponentMenu("EAStudio/Sky/Visual Environment")]
    public class VisualEnvironment : VolumeComponent
    {
        [Tooltip("天空渲染类型：None(无)、HDRI(全景贴图)、Procedural(物理大气程序化天空)。")]
        public SkyTypeParameter skyType = new SkyTypeParameter(SkyType.HDRI);

        [Header("环境光照 (Environment Lighting)")]
        [Tooltip("Ambient probe mode: Dynamic follows the displayed sky, Static updates when sky state changes, or Off to disable updates.")]
        public SkyAmbientModeParameter skyAmbientMode = new SkyAmbientModeParameter(SkyAmbientMode.Dynamic);

        [Tooltip("环境光照（漫反射球谐 / Ambient SH）线性强度倍率，对标 Lighting 窗口中的 Environment Lighting -> Intensity Multiplier。")]
        public MinFloatParameter lightingMultiplier = new MinFloatParameter(1f, 0f);

        [Header("Background Clouds")]
        [Tooltip("Specifies the type of background cloud used by this Volume.")]
        public CloudTypeParameter cloudType = new CloudTypeParameter(CloudType.None);
    }
}

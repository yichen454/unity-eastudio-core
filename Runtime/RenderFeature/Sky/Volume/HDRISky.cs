using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace EAStudio.Core.RenderFeature.Sky
{
    [Serializable]
    public sealed class SkyReflectionModeParameter : VolumeParameter<SkyReflectionMode>
    {
        public SkyReflectionModeParameter(SkyReflectionMode value, bool overrideState = false) : base(value, overrideState) { }
    }

    public enum SkyReflectionResolution { Low = 64, Medium = 128, High = 256, Ultra = 512 }

    [Serializable]
    public sealed class SkyReflectionResolutionParameter : VolumeParameter<SkyReflectionResolution>
    {
        public SkyReflectionResolutionParameter(SkyReflectionResolution value, bool overrideState = false) : base(value, overrideState) { }
    }

    [Serializable]
    public sealed class CubemapParameter : VolumeParameter<Cubemap>
    {
        public CubemapParameter(Cubemap value, bool overrideState = false) : base(value, overrideState) { }
    }

    [Serializable, VolumeComponentMenu("EAStudio/Sky/HDRI Sky")]
    public class HDRISky : SkySettings
    {
        [Tooltip("HDRI 立方体贴图 (Cubemap)。")]
        public CubemapParameter hdriSky = new CubemapParameter(null, true);

        [Tooltip("天空盒绕 Y 轴的水平旋转角度（0-360度）。")]
        public ClampedFloatParameter rotation = new ClampedFloatParameter(0f, 0f, 360f, true);

        [Tooltip("天空盒颜色色调叠加乘数。默认值 #808080（对齐 Unity 原生 Skybox 默认中性灰）。")]
        public ColorParameter tint = new ColorParameter(new Color32(0x80, 0x80, 0x80, 0xFF), false, false, true, true);

        [Header("Environment Reflections")]
        [Tooltip("Off preserves the scene reflection. OnChanged updates when the HDRI appearance changes. Realtime updates at the configured interval. Clouds and scene objects are excluded.")]
        public SkyReflectionModeParameter reflectionMode = new SkyReflectionModeParameter(SkyReflectionMode.Off);

        [Tooltip("Minimum time in seconds between reflection captures, including OnChanged updates.")]
        public ClampedFloatParameter reflectionUpdateInterval = new ClampedFloatParameter(1f, 0.1f, 60f);

        [Tooltip("Cubemap face size: Low 64, Medium 128, High 256, Ultra 512. Higher resolutions increase capture and filtering cost.")]
        public SkyReflectionResolutionParameter reflectionResolution = new SkyReflectionResolutionParameter(SkyReflectionResolution.Medium);

        public HDRISky()
        {
            hdriSky.overrideState = true;
            rotation.overrideState = true;
            tint.overrideState = true;
            exposure.overrideState = true;

            exposure.value = 1.0f;
            tint.value = new Color32(0x80, 0x80, 0x80, 0xFF);
            rotation.value = 0f;
        }

        public override int GetParameterHashCode()
        {
            unchecked
            {
                int hash = base.GetParameterHashCode();
                hash = hash * 31 + (hdriSky.value != null ? hdriSky.value.GetInstanceID() : 0);
                hash = hash * 31 + hdriSky.overrideState.GetHashCode();
                hash = hash * 31 + rotation.value.GetHashCode();
                hash = hash * 31 + rotation.overrideState.GetHashCode();
                hash = hash * 31 + tint.value.GetHashCode();
                hash = hash * 31 + tint.overrideState.GetHashCode();
                return hash;
            }
        }
    }
}

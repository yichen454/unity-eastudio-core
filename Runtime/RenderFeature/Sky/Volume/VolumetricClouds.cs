using System;
using UnityEngine.Rendering;

namespace EAStudio.Core.RenderFeature.Sky
{
    /// <summary>
    /// Reserved volume component for future volumetric cloud rendering.
    /// It deliberately has no controls or render path yet.
    /// </summary>
    [Serializable, VolumeComponentMenu("EAStudio/Sky/Volumetric Clouds (Placeholder)")]
    public sealed class VolumetricClouds : VolumeComponent
    {
    }
}

using System;
using System.IO;
using EAStudio.Core.RenderFeature.Sky;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace EAStudio.Core.Editor
{
    /// <summary>
    /// Generates upper-hemisphere lat-long cloud coverage maps for the Sky CloudLayer component.
    /// </summary>
    public sealed class CloudMapGeneratorWindow : EditorWindow
    {
        private enum WeatherPreset
        {
            Custom,
            Clear,
            FairWeather,
            Overcast,
            Storm,
            Cirrus
        }

        private enum NoiseType
        {
            Perlin,
            Billow,
            Cellular
        }

        private enum OutputResolution
        {
            R256 = 256,
            R512 = 512,
            R1024 = 1024,
            R2048 = 2048
        }

        private WeatherPreset _preset = WeatherPreset.FairWeather;
        private NoiseType _noiseType = NoiseType.Billow;
        private OutputResolution _resolution = OutputResolution.R512;
        private int _seed = 2024;
        private int _octaves = 5;
        private float _scale = 2.4f;
        private float _detailScale = 7.0f;
        private float _persistence = 0.5f;
        private float _lacunarity = 2.0f;
        private float _coverage = 0.42f;
        private float _density = 0.78f;
        private float _softness = 0.28f;
        private float _contrast = 1.15f;
        private Texture2D _referenceMap;
        private float _referenceBlend;
        private float _referenceContrast = 1.0f;
        private bool _referenceInvert;

        private float _layerOpacity = 1.0f;
        private float _altitude = 2000.0f;
        private float _horizonFade = 5.0f;
        private float _windSpeed = 20.0f;
        private float _thickness = 0.5f;
        private int _raymarchSteps = 6;

        private Texture2D _preview;
        private Texture2D _generated;
        private Vector2 _scroll;
        private bool _isGenerating;

        [MenuItem("Tools/EAStudio/Sky/Cloud Map Generator")]
        public static void Open()
        {
            var window = GetWindow<CloudMapGeneratorWindow>("Cloud Map Generator");
            window.minSize = new Vector2(470.0f, 700.0f);
        }

        private void OnEnable()
        {
            ApplyPreset(WeatherPreset.FairWeather);
        }

        private void OnDisable()
        {
            DestroyPreview();
        }

        private void OnGUI()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            EditorGUILayout.HelpBox(
                "Generate a 2:1 upper-hemisphere lat-long cloud map for EAStudio Sky. Texture V=0 is the horizon and V=1 is the zenith. Cloud density is evaluated from the inverse runtime direction-to-UV projection. The map is horizontally tileable and can be blended with a reference cloud image.",
                MessageType.Info);

            DrawWeatherSection();
            DrawNoiseSection();
            DrawReferenceSection();
            DrawSkySection();
            DrawPreviewSection();
            DrawOutputSection();

            EditorGUILayout.EndScrollView();
        }

        private void DrawWeatherSection()
        {
            EditorGUILayout.LabelField("Weather Preset", EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            _preset = (WeatherPreset)EditorGUILayout.EnumPopup("Preset", _preset);
            if (EditorGUI.EndChangeCheck() && _preset != WeatherPreset.Custom)
                ApplyPreset(_preset);

            using (new EditorGUI.DisabledScope(_preset == WeatherPreset.Custom))
            {
                if (GUILayout.Button("Apply Preset Values"))
                    ApplyPreset(_preset);
            }

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Randomize Seed"))
            {
                _seed = UnityEngine.Random.Range(int.MinValue, int.MaxValue);
                DestroyPreview();
                Repaint();
            }

            EditorGUILayout.LabelField($"Seed: {_seed}", EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();
        }

        private void DrawNoiseSection()
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Noise", EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            _noiseType = (NoiseType)EditorGUILayout.EnumPopup("Type", _noiseType);
            _resolution = (OutputResolution)EditorGUILayout.EnumPopup("Resolution", _resolution);
            EditorGUILayout.LabelField("Output Size", $"{(int)_resolution} x {(int)_resolution / 2}", EditorStyles.miniLabel);
            _octaves = EditorGUILayout.IntSlider("Octaves", _octaves, 1, 8);
            _scale = EditorGUILayout.Slider("Shape Scale", _scale, 0.25f, 12.0f);
            _detailScale = EditorGUILayout.Slider("Detail Scale", _detailScale, 1.0f, 32.0f);
            _persistence = EditorGUILayout.Slider("Persistence", _persistence, 0.1f, 0.9f);
            _lacunarity = EditorGUILayout.Slider("Lacunarity", _lacunarity, 1.2f, 4.0f);
            _coverage = EditorGUILayout.Slider("Coverage", _coverage, 0.0f, 1.0f);
            _density = EditorGUILayout.Slider("Density", _density, 0.05f, 1.0f);
            _softness = EditorGUILayout.Slider("Edge Softness", _softness, 0.01f, 0.9f);
            _contrast = EditorGUILayout.Slider("Contrast", _contrast, 0.25f, 3.0f);
            if (EditorGUI.EndChangeCheck())
                _preset = WeatherPreset.Custom;
        }

        private void DrawReferenceSection()
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Reference Cloud Map", EditorStyles.boldLabel);
            _referenceMap = (Texture2D)EditorGUILayout.ObjectField(
                "Texture", _referenceMap, typeof(Texture2D), false);
            using (new EditorGUI.DisabledScope(_referenceMap == null))
            {
                _referenceBlend = EditorGUILayout.Slider("Blend", _referenceBlend, 0.0f, 1.0f);
                _referenceContrast = EditorGUILayout.Slider("Contrast", _referenceContrast, 0.25f, 3.0f);
                _referenceInvert = EditorGUILayout.Toggle("Invert", _referenceInvert);
            }

            if (_referenceMap != null && !_referenceMap.isReadable)
                EditorGUILayout.HelpBox("The reference texture is not readable. It will be copied through a temporary RenderTexture during generation.", MessageType.None);
        }

        private void DrawSkySection()
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Sky CloudLayer", EditorStyles.boldLabel);
            _layerOpacity = EditorGUILayout.Slider("Layer Opacity", _layerOpacity, 0.0f, 1.0f);
            _altitude = EditorGUILayout.FloatField("Altitude (m)", _altitude);
            _horizonFade = EditorGUILayout.Slider("Horizon Fade (deg)", _horizonFade, 0.0f, 45.0f);
            _windSpeed = EditorGUILayout.FloatField("Wind Speed (m/s)", _windSpeed);
            _thickness = EditorGUILayout.Slider("Raymarch Density", _thickness, 0.0f, 1.0f);
            _raymarchSteps = EditorGUILayout.IntSlider("Raymarch Steps", _raymarchSteps, 2, 32);

            VolumeProfile profile = GetSelectedVolumeProfile();
            string selectedName = profile == null ? "No VolumeProfile selected" : profile.name;
            EditorGUILayout.LabelField("Selected Profile", selectedName, EditorStyles.miniLabel);
            using (new EditorGUI.DisabledScope(profile == null))
            {
                if (GUILayout.Button("Apply Settings to Selected VolumeProfile"))
                    ApplyToProfile(profile, _generated);
            }
        }

        private void DrawPreviewSection()
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Preview", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(_isGenerating))
            {
                if (GUILayout.Button("Generate Preview", GUILayout.Height(28)))
                    GeneratePreview();
            }

            if (_preview == null)
                return;

            Rect rect = GUILayoutUtility.GetAspectRect(2.0f, GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(rect, new Color(0.12f, 0.12f, 0.12f));
            GUI.DrawTexture(rect, _preview, ScaleMode.ScaleToFit, false);
            EditorGUILayout.LabelField("White represents cloud coverage. The bottom row is the horizon, the top row is the zenith, and the left and right edges tile seamlessly.", EditorStyles.miniLabel);
        }

        private void DrawOutputSection()
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Output", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(_isGenerating))
            {
                if (GUILayout.Button("Generate and Save PNG", GUILayout.Height(32)))
                    SaveGeneratedMap();
            }
        }

        private void ApplyPreset(WeatherPreset preset)
        {
            _preset = preset;
            switch (preset)
            {
                case WeatherPreset.Clear:
                    SetPresetValues(NoiseType.Perlin, 1.8f, 5.0f, 0.45f, 0.38f, 0.16f, 1.0f, 0.12f, 2200.0f, 4.0f, 14.0f, 0.25f, 4);
                    break;
                case WeatherPreset.FairWeather:
                    SetPresetValues(NoiseType.Billow, 2.4f, 7.0f, 0.50f, 0.42f, 0.28f, 1.15f, 0.78f, 2000.0f, 5.0f, 20.0f, 0.50f, 6);
                    break;
                case WeatherPreset.Overcast:
                    SetPresetValues(NoiseType.Billow, 1.4f, 4.5f, 0.58f, 0.72f, 0.38f, 1.25f, 0.92f, 1600.0f, 8.0f, 12.0f, 0.68f, 8);
                    break;
                case WeatherPreset.Storm:
                    SetPresetValues(NoiseType.Cellular, 1.1f, 6.5f, 0.62f, 0.86f, 0.48f, 1.55f, 1.0f, 1200.0f, 12.0f, 28.0f, 0.90f, 12);
                    break;
                case WeatherPreset.Cirrus:
                    SetPresetValues(NoiseType.Perlin, 5.8f, 18.0f, 0.42f, 0.25f, 0.18f, 1.35f, 0.48f, 6500.0f, 10.0f, 32.0f, 0.22f, 4);
                    break;
            }

            DestroyPreview();
            Repaint();
        }

        private void SetPresetValues(
            NoiseType noiseType,
            float scale,
            float detailScale,
            float persistence,
            float coverage,
            float softness,
            float contrast,
            float density,
            float altitude,
            float horizonFade,
            float windSpeed,
            float thickness,
            int raymarchSteps)
        {
            _noiseType = noiseType;
            _scale = scale;
            _detailScale = detailScale;
            _persistence = persistence;
            _coverage = coverage;
            _softness = softness;
            _contrast = contrast;
            _density = density;
            _layerOpacity = 1.0f;
            _altitude = altitude;
            _horizonFade = horizonFade;
            _windSpeed = windSpeed;
            _thickness = thickness;
            _raymarchSteps = raymarchSteps;
        }

        private void GeneratePreview()
        {
            Texture2D result = GenerateMap((int)_resolution);
            if (result == null)
                return;

            DestroyPreview();
            _preview = result;
            _preview.name = "CloudMapPreview";
            _preview.hideFlags = HideFlags.HideAndDontSave;
            Repaint();
        }

        private Texture2D GenerateMap(int width)
        {
            _isGenerating = true;
            try
            {
                // CloudGenerator.shader stretches the upper hemisphere into a 2:1 lat-long target.
                int height = Mathf.Max(1, width / 2);
                Color32[] referencePixels = null;
                int referenceWidth = 0;
                int referenceHeight = 0;
                if (_referenceMap != null && _referenceBlend > 0.0f)
                    referencePixels = ReadReferencePixels(_referenceMap, out referenceWidth, out referenceHeight);

                var pixels = new Color32[width * height];
                for (int y = 0; y < height; y++)
                {
                    if (EditorUtility.DisplayCancelableProgressBar("Generating Cloud Map", $"Row {y + 1} / {height}", (float)y / height))
                        return null;

                    float v = (y + 0.5f) / height;
                    for (int x = 0; x < width; x++)
                    {
                        float u = (x + 0.5f) / width;
                        // Reverse DirectionToCloudUV in CloudGenerator.shader before sampling noise. This keeps
                        // the generated pattern in the same spherical domain as the runtime cloud sampler.
                        Vector3 cloudDirection = CloudDirectionFromUV(u, v);
                        float shape = SampleFractalNoise(cloudDirection, _scale, _noiseType, _octaves);
                        float detail = SampleFractalNoise(cloudDirection, _detailScale, NoiseType.Perlin, Mathf.Min(4, _octaves));
                        float threshold = Mathf.Lerp(0.80f, 0.20f, _coverage);
                        float cloud = SmoothStep(threshold - _softness, threshold + _softness, shape);
                        cloud *= Mathf.Lerp(0.75f, 1.25f, detail);
                        cloud = Mathf.Pow(Mathf.Clamp01(cloud), Mathf.Lerp(1.8f, 0.55f, _density));
                        cloud = Mathf.Clamp01((cloud - 0.5f) * _contrast + 0.5f);

                        if (referencePixels != null)
                        {
                            float reference = SampleReference(referencePixels, referenceWidth, referenceHeight, u, v);
                            reference = Mathf.Clamp01((reference - 0.5f) * _referenceContrast + 0.5f);
                            if (_referenceInvert)
                                reference = 1.0f - reference;
                            cloud = Mathf.Lerp(cloud, reference, _referenceBlend);
                        }

                        byte value = (byte)Mathf.RoundToInt(Mathf.Clamp01(cloud) * 255.0f);
                        pixels[y * width + x] = new Color32(value, value, value, 255);
                    }
                }

                var texture = new Texture2D(width, height, TextureFormat.RGBA32, true, true)
                {
                    filterMode = FilterMode.Trilinear,
                    name = "CloudMap"
                };
                texture.wrapModeU = TextureWrapMode.Repeat;
                texture.wrapModeV = TextureWrapMode.Clamp;
                texture.SetPixels32(pixels);
                texture.Apply(true, false);
                return texture;
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                _isGenerating = false;
            }
        }

        private void SaveGeneratedMap()
        {
            Texture2D map = GenerateMap((int)_resolution);
            if (map == null)
                return;

            string defaultName = $"CloudMap_{_preset}_{_seed}";
            string path = EditorUtility.SaveFilePanelInProject(
                "Save Cloud Map", defaultName, "png", "Choose a destination for the generated cloud map.");
            if (string.IsNullOrEmpty(path))
            {
                DestroyImmediate(map);
                return;
            }

            try
            {
                File.WriteAllBytes(path, map.EncodeToPNG());
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer != null)
                {
                    importer.textureType = TextureImporterType.Default;
                    importer.sRGBTexture = false;
                    importer.alphaSource = TextureImporterAlphaSource.FromInput;
                    importer.mipmapEnabled = true;
                    importer.wrapModeU = TextureWrapMode.Repeat;
                    importer.wrapModeV = TextureWrapMode.Clamp;
                    importer.filterMode = FilterMode.Trilinear;
                    importer.SaveAndReimport();
                }

                _generated = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                EditorGUIUtility.PingObject(_generated);
                VolumeProfile profile = GetSelectedVolumeProfile();
                if (profile != null)
                    ApplyToProfile(profile, _generated);
            }
            finally
            {
                DestroyImmediate(map);
            }
        }

        private void ApplyToProfile(VolumeProfile profile, Texture2D cloudMap)
        {
            if (profile == null)
                return;

            Undo.RecordObject(profile, "Apply Cloud Weather Preset");
            if (!profile.TryGet<CloudLayer>(out var layer))
                layer = profile.Add<CloudLayer>();
            Undo.RecordObject(layer, "Apply Cloud Weather Preset");

            SetOverride(layer.opacity, _layerOpacity);
            SetOverride(layer.upperHemisphereOnly, true);
            SetOverride(layer.resolution, CloudResolution.Half);
            if (cloudMap != null)
                SetOverride(layer.cloudMap, cloudMap);
            SetOverride(layer.opacityR, 1.0f);
            SetOverride(layer.opacityG, 0.0f);
            SetOverride(layer.opacityB, 0.0f);
            SetOverride(layer.opacityA, 0.0f);
            SetOverride(layer.altitude, Mathf.Max(0.0f, _altitude));
            SetOverride(layer.horizonFade, _horizonFade);
            SetOverride(layer.scrollSpeed, Mathf.Max(0.0f, _windSpeed));
            SetOverride(layer.lighting, true);
            SetOverride(layer.steps, _raymarchSteps);
            SetOverride(layer.thickness, _thickness);

            EditorUtility.SetDirty(layer);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            ShowNotification(new GUIContent("CloudLayer settings applied"));
        }

        private static void SetOverride<T>(VolumeParameter<T> parameter, T value)
        {
            parameter.overrideState = true;
            parameter.value = value;
        }

        private static VolumeProfile GetSelectedVolumeProfile()
        {
            if (Selection.activeObject is VolumeProfile assetProfile)
                return assetProfile;

            GameObject selectedObject = Selection.activeGameObject;
            if (selectedObject == null)
                return null;
            var volume = selectedObject.GetComponent<Volume>();
            return volume == null ? null : volume.sharedProfile;
        }

        private static Vector3 CloudDirectionFromUV(float u, float v)
        {
            float azimuth = (u - 0.5f) * (2.0f * Mathf.PI);
            float elevation = Mathf.Clamp01(v) * (0.5f * Mathf.PI);
            float cosElevation = Mathf.Cos(elevation);
            return new Vector3(
                Mathf.Sin(azimuth) * cosElevation,
                Mathf.Sin(elevation),
                Mathf.Cos(azimuth) * cosElevation);
        }

        private float SampleFractalNoise(Vector3 cloudDirection, float baseScale, NoiseType noiseType, int octaves)
        {
            float total = 0.0f;
            float amplitude = 1.0f;
            float normalization = 0.0f;
            float frequency = 1.0f;
            for (int octave = 0; octave < octaves; octave++)
            {
                Vector3 samplePoint = CloudNoisePoint(cloudDirection, baseScale * frequency);
                float value = noiseType == NoiseType.Cellular
                    ? CellularNoise(samplePoint, _seed + octave * 101)
                    : ValueNoise(samplePoint, _seed + octave * 101);
                if (noiseType == NoiseType.Billow)
                    value = 1.0f - Mathf.Abs(value * 2.0f - 1.0f);
                total += value * amplitude;
                normalization += amplitude;
                amplitude *= _persistence;
                frequency *= _lacunarity;
            }

            return normalization > 0.0f ? total / normalization : 0.5f;
        }

        private static Vector3 CloudNoisePoint(Vector3 cloudDirection, float scale)
        {
            // The spherical direction components make all longitudes converge at the zenith. This avoids
            // radial spokes when the equirectangular hemisphere is projected back onto the sky dome.
            // The offsets keep the longitude seam away from integer lattice boundaries.
            return new Vector3(
                cloudDirection.z * scale + 0.37f,
                cloudDirection.x * scale + 0.53f,
                cloudDirection.y * scale + 0.71f);
        }

        private static float ValueNoise(Vector3 point, int seed)
        {
            int x0 = Mathf.FloorToInt(point.x);
            int y0 = Mathf.FloorToInt(point.y);
            int z0 = Mathf.FloorToInt(point.z);
            float tx = point.x - x0;
            float ty = point.y - y0;
            float tz = point.z - z0;
            float sx = Fade(tx);
            float sy = Fade(ty);
            float sz = Fade(tz);

            float x00 = Mathf.Lerp(Hash01(x0, y0, z0, seed), Hash01(x0 + 1, y0, z0, seed), sx);
            float x10 = Mathf.Lerp(Hash01(x0, y0 + 1, z0, seed), Hash01(x0 + 1, y0 + 1, z0, seed), sx);
            float x01 = Mathf.Lerp(Hash01(x0, y0, z0 + 1, seed), Hash01(x0 + 1, y0, z0 + 1, seed), sx);
            float x11 = Mathf.Lerp(Hash01(x0, y0 + 1, z0 + 1, seed), Hash01(x0 + 1, y0 + 1, z0 + 1, seed), sx);
            return Mathf.Lerp(Mathf.Lerp(x00, x10, sy), Mathf.Lerp(x01, x11, sy), sz);
        }

        private static float CellularNoise(Vector3 point, int seed)
        {
            int cellX = Mathf.FloorToInt(point.x);
            int cellY = Mathf.FloorToInt(point.y);
            int cellZ = Mathf.FloorToInt(point.z);
            float nearest = float.MaxValue;
            for (int offsetZ = -1; offsetZ <= 1; offsetZ++)
            for (int offsetY = -1; offsetY <= 1; offsetY++)
            for (int offsetX = -1; offsetX <= 1; offsetX++)
            {
                int sampleX = cellX + offsetX;
                int sampleY = cellY + offsetY;
                int sampleZ = cellZ + offsetZ;
                Vector3 featurePoint = new Vector3(
                    sampleX + Hash01(sampleX, sampleY, sampleZ, seed),
                    sampleY + Hash01(sampleX, sampleY, sampleZ, seed + 37),
                    sampleZ + Hash01(sampleX, sampleY, sampleZ, seed + 73));
                nearest = Mathf.Min(nearest, (featurePoint - point).sqrMagnitude);
            }

            return 1.0f - Mathf.Clamp01(Mathf.Sqrt(nearest));
        }

        private static float Hash01(int x, int y, int z, int seed)
        {
            unchecked
            {
                uint hash = (uint)(x * 374761393 + y * 668265263 + z * 1274126177 + seed * 1442695041);
                hash ^= hash >> 13;
                hash *= 2246822519u;
                hash ^= hash >> 16;
                return (hash & 0x00FFFFFFu) / 16777215.0f;
            }
        }

        private static float Fade(float value)
        {
            return value * value * (3.0f - 2.0f * value);
        }

        private static float SmoothStep(float edge0, float edge1, float value)
        {
            if (Mathf.Abs(edge1 - edge0) < 0.0001f)
                return value >= edge1 ? 1.0f : 0.0f;
            float t = Mathf.Clamp01((value - edge0) / (edge1 - edge0));
            return t * t * (3.0f - 2.0f * t);
        }

        private static Color32[] ReadReferencePixels(Texture2D texture, out int width, out int height)
        {
            width = texture.width;
            height = texture.height;
            try
            {
                return texture.GetPixels32();
            }
            catch (UnityException)
            {
                RenderTexture temporary = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
                RenderTexture previous = RenderTexture.active;
                var copy = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
                try
                {
                    Graphics.Blit(texture, temporary);
                    RenderTexture.active = temporary;
                    copy.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    copy.Apply(false, true);
                    return copy.GetPixels32();
                }
                finally
                {
                    RenderTexture.active = previous;
                    RenderTexture.ReleaseTemporary(temporary);
                    DestroyImmediate(copy);
                }
            }
        }

        private static float SampleReference(Color32[] pixels, int width, int height, float u, float v)
        {
            float x = Mathf.Repeat(u, 1.0f) * width - 0.5f;
            float y = Mathf.Clamp01(v) * (height - 1);
            int x0 = Mathf.FloorToInt(x);
            int y0 = Mathf.Clamp(Mathf.FloorToInt(y), 0, height - 1);
            int x1 = x0 + 1;
            int y1 = Mathf.Clamp(y0 + 1, 0, height - 1);
            float tx = x - x0;
            float ty = y - y0;
            x0 = Mod(x0, width);
            x1 = Mod(x1, width);
            float a = Luminance(pixels[y0 * width + x0]);
            float b = Luminance(pixels[y0 * width + x1]);
            float c = Luminance(pixels[y1 * width + x0]);
            float d = Luminance(pixels[y1 * width + x1]);
            return Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), ty);
        }

        private static float Luminance(Color32 color)
        {
            return (color.r * 0.299f + color.g * 0.587f + color.b * 0.114f) / 255.0f;
        }

        private static int Mod(int value, int modulus)
        {
            int result = value % modulus;
            return result < 0 ? result + modulus : result;
        }

        private void DestroyPreview()
        {
            if (_preview != null)
                DestroyImmediate(_preview);
            _preview = null;
        }
    }
}

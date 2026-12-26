using EAStudio.Core.RenderFeature.Sky;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;

namespace EAStudio.Core.Editor
{
    [CustomEditor(typeof(VisualEnvironment))]
    public sealed class VisualEnvironmentEditor : VolumeComponentEditor
    {
        private SerializedDataParameter m_SkyType;
        private SerializedDataParameter m_SkyAmbientMode;
        private SerializedDataParameter m_LightingMultiplier;
        private SerializedDataParameter m_CloudType;

        public override void OnEnable()
        {
            var fetcher = new PropertyFetcher<VisualEnvironment>(serializedObject);
            m_SkyType = Unpack(fetcher.Find(x => x.skyType));
            m_SkyAmbientMode = Unpack(fetcher.Find(x => x.skyAmbientMode));
            m_LightingMultiplier = Unpack(fetcher.Find(x => x.lightingMultiplier));
            m_CloudType = Unpack(fetcher.Find(x => x.cloudType));
        }

        public override void OnInspectorGUI()
        {
            PropertyField(m_SkyType, new GUIContent("Sky Type", "Specifies the type of sky this Volume uses."));

            using (var scope = new OverridablePropertyScope(
                       m_CloudType,
                       new GUIContent("Background Clouds", "Specifies the type of background cloud this Volume uses."),
                       this))
            {
                if (scope.displayed)
                {
                    int value = m_CloudType.value.intValue == (int)CloudType.CloudLayer
                        ? (int)CloudType.CloudLayer
                        : (int)CloudType.None;
                    value = EditorGUILayout.Popup(scope.label, value, new[] { "None", "Cloud Layer" });
                    m_CloudType.value.intValue = value == 1 ? (int)CloudType.CloudLayer : (int)CloudType.None;
                }
            }

            PropertyField(m_SkyAmbientMode, new GUIContent(
                "Ambient Mode",
                "Dynamic uses the currently displayed sky. Static keeps the evaluated probe until sky state changes."));
            PropertyField(m_LightingMultiplier, new GUIContent("Lighting Multiplier"));
        }
    }
}

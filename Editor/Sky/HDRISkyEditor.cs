using EAStudio.Core.RenderFeature.Sky;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;

namespace EAStudio.Core.Editor
{
    [CustomEditor(typeof(HDRISky))]
    public sealed class HDRISkyEditor : VolumeComponentEditor
    {
        private SerializedDataParameter m_Cubemap, m_Rotation, m_Tint, m_Exposure;
        private SerializedDataParameter m_Mode, m_Interval, m_Resolution;

        public override void OnEnable()
        {
            var fetcher = new PropertyFetcher<HDRISky>(serializedObject);
            m_Cubemap = Unpack(fetcher.Find(x => x.hdriSky));
            m_Rotation = Unpack(fetcher.Find(x => x.rotation));
            m_Tint = Unpack(fetcher.Find(x => x.tint));
            m_Exposure = Unpack(fetcher.Find(x => x.exposure));
            m_Mode = Unpack(fetcher.Find(x => x.reflectionMode));
            m_Interval = Unpack(fetcher.Find(x => x.reflectionUpdateInterval));
            m_Resolution = Unpack(fetcher.Find(x => x.reflectionResolution));
        }

        public override void OnInspectorGUI()
        {
            PropertyField(m_Cubemap);
            PropertyField(m_Rotation);
            PropertyField(m_Tint);
            PropertyField(m_Exposure);
            // The mode's Header attribute draws the Environment Reflections section.
            PropertyField(m_Mode, new GUIContent("Reflection Mode"));
            PropertyField(m_Interval, new GUIContent("Update Interval (Seconds)"));
            PropertyField(m_Resolution, new GUIContent("Resolution"));
        }
    }
}

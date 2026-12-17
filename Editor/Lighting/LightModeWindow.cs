using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EAStudio.Core.Editor
{
    public sealed class LightModeWindow : EditorWindow
    {
        private enum Scope { Hierarchy, LoadedScenes }

        [SerializeField] private Scope scope;
        [SerializeField] private GameObject root;
        [SerializeField] private bool includeInactive = true;
        [SerializeField] private LightmapBakeType mode = LightmapBakeType.Realtime;
        private string result;

        [MenuItem("Tools/EAStudio/光照/灯光模式批量设置")]
        public static void Open()
        {
            var window = GetWindow<LightModeWindow>("灯光模式批量设置");
            window.minSize = new Vector2(380f, 220f);
            window.root = Selection.activeGameObject;
        }

        private void OnGUI()
        {
            scope = (Scope)EditorGUILayout.Popup("范围", (int)scope, new[] { "物体层级", "所有已加载场景" });
            if (scope == Scope.Hierarchy)
            {
                root = (GameObject)EditorGUILayout.ObjectField("根物体", root, typeof(GameObject), true);
                if (GUILayout.Button("使用当前选中物体")) root = Selection.activeGameObject;
            }
            includeInactive = EditorGUILayout.Toggle("包含未激活物体", includeInactive);
            mode = (LightmapBakeType)EditorGUILayout.IntPopup("灯光模式", (int)mode,
                new[] { "实时 (Realtime)", "混合 (Mixed)", "烘焙 (Baked)" },
                new[] { (int)LightmapBakeType.Realtime, (int)LightmapBakeType.Mixed, (int)LightmapBakeType.Baked });
            EditorGUILayout.HelpBox("修改范围内的 Light 组件，包括禁用的组件。支持撤销及预制体实例覆盖；不会自动烘焙或保存场景。", MessageType.Info);

            bool validRoot = root != null && !EditorUtility.IsPersistent(root) && root.scene.IsValid() && root.scene.isLoaded;
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || (scope == Scope.Hierarchy && !validRoot)))
            {
                if (GUILayout.Button("应用灯光模式")) Apply();
            }
            if (!string.IsNullOrEmpty(result)) EditorGUILayout.HelpBox(result, MessageType.Info);
        }

        private void Apply()
        {
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("批量设置灯光模式");
            int count = 0;
            try
            {
                if (scope == Scope.Hierarchy)
                {
                    count += ApplyToRoot(root);
                }
                else
                {
                    for (int i = 0; i < SceneManager.sceneCount; i++)
                    {
                        Scene scene = SceneManager.GetSceneAt(i);
                        if (!scene.isLoaded) continue;
                        foreach (GameObject sceneRoot in scene.GetRootGameObjects())
                            count += ApplyToRoot(sceneRoot);
                    }
                }
                result = $"已修改 {count} 个灯光。可通过撤销恢复。";
            }
            finally
            {
                Undo.CollapseUndoOperations(group);
            }
        }

        private int ApplyToRoot(GameObject target)
        {
            int count = 0;
            foreach (Light light in target.GetComponentsInChildren<Light>(includeInactive))
            {
                if (!includeInactive && !light.gameObject.activeInHierarchy) continue;
                if (light.lightmapBakeType == mode) continue;
                Undo.RecordObject(light, "修改灯光模式");
                light.lightmapBakeType = mode;
                if (PrefabUtility.IsPartOfPrefabInstance(light))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(light);
                EditorUtility.SetDirty(light);
                EditorSceneManager.MarkSceneDirty(light.gameObject.scene);
                count++;
            }
            return count;
        }
    }
}

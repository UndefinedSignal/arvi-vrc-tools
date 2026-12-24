using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDKBase.Editor.BuildPipeline;
using Tracking = VRC.SDKBase.VRC_AnimatorTrackingControl.TrackingType;

namespace ArVi.StandUp.Editor
{
    internal static class StandUpInstaller
    {
        private const string PrefabGuid = "241334f24567c0d4fb8e12f7a8e18f05";
        private const string Menu = "Tools/ArVi/Stand Up/Add to Selected Avatar";

        [MenuItem(Menu)]
        private static void Add()
        {
            var selected = Selection.activeGameObject;
            var avatar = selected ? selected.GetComponentInParent<VRCAvatarDescriptor>(true) : null;
            if (!avatar || EditorUtility.IsPersistent(avatar) || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog("ArVi Stand Up",
                    "Select an avatar or one of its children in the scene outside Play Mode.", "OK");
                return;
            }

            var existing = FindExisting(avatar);
            if (existing)
            {
                Selection.activeGameObject = existing;
                EditorUtility.DisplayDialog("ArVi Stand Up",
                    "This avatar already has Stand Up. The existing controls are selected.", "OK");
                return;
            }

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(PrefabGuid));
            if (!prefab || GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(prefab) != 0)
            {
                EditorUtility.DisplayDialog("ArVi Stand Up",
                    "Check that the Stand Up prefab and VRCFury are installed.", "OK");
                return;
            }

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, avatar.transform);
            Undo.RegisterCreatedObjectUndo(instance, "Add ArVi Stand Up");
            EditorSceneManager.MarkSceneDirty(avatar.gameObject.scene);
            Selection.activeGameObject = instance;
        }

        internal static GameObject FindExisting(VRCAvatarDescriptor avatar)
        {
            foreach (var component in avatar.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (!component || component.GetType().Name != "VRCFury") continue;
                var feature = new SerializedObject(component).FindProperty("content");
                var param = feature?.FindPropertyRelative("globalParam")?.stringValue;
                var label = feature?.FindPropertyRelative("name")?.stringValue;
                if (param == "ArVi/StandUp" || param == "NoodleStandUp" || label == "Settings/Stand Up")
                    return component.gameObject;
            }
            return null;
        }
    }

    // VRCFury combines tracking requests from multiple controllers. A station can
    // change tracking after entry, so the two active states must reassert it.
    public sealed class StandUpTracking : IVRCSDKPreprocessAvatarCallback
    {
        public int callbackOrder => int.MaxValue - 100;

        public bool OnPreprocessAvatar(GameObject obj)
        {
            var avatar = obj.GetComponent<VRCAvatarDescriptor>();
            if (!avatar || avatar.baseAnimationLayers == null) return true;
            var fx = avatar.baseAnimationLayers.FirstOrDefault(x =>
                x.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController as AnimatorController;
            if (!fx || !fx.parameters.Any(p => p.name == "ArVi/StandUp")) return true;

            // Only touch this prefab's generated layer. Leave the source controller alone.
            foreach (var layer in fx.layers.Where(x => x.name.StartsWith("[VF") &&
                                                       x.name.EndsWith("ArVi Stand Up - FBT")))
            {
                foreach (var child in layer.stateMachine.states)
                {
                    var state = child.state;
                    bool restore = state.name == "Return to seat";
                    if (!restore && state.name != "Stand Up" && state.name != "Maintain FBT") continue;

                    // These states contain only tracking instructions in the source.
                    // Remove synthesized drivers to avoid leaving a hip inhibitor set.
                    if (state.behaviours.Any(b => b is VRCAvatarParameterDriver))
                        state.behaviours = state.behaviours.Where(b => !(b is VRCAvatarParameterDriver)).ToArray();

                    var tc = state.behaviours.OfType<VRCAnimatorTrackingControl>().FirstOrDefault();
                    if (!tc) tc = state.AddStateMachineBehaviour<VRCAnimatorTrackingControl>();
                    tc.trackingHip = tc.trackingLeftFoot = tc.trackingRightFoot =
                        restore ? Tracking.Animation : Tracking.Tracking;
                    if (!restore)
                        tc.trackingHead = tc.trackingLeftHand = tc.trackingRightHand = Tracking.Tracking;
                    EditorUtility.SetDirty(tc);
                    EditorUtility.SetDirty(state);
                }
            }
            return true;
        }
    }
}
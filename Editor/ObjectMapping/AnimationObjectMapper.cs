using System;
using System.Collections.Generic;
using Anatawa12.AvatarOptimizer.API;
using UnityEditor;
using UnityEngine;
using UnityEngine.Profiling;

namespace Anatawa12.AvatarOptimizer
{
    internal class AnimationObjectMapper
    {
        readonly GameObject _rootGameObject;
        readonly BeforeGameObjectTree _beforeGameObjectTree;
        readonly ObjectMapping _objectMapping;
        // The Animator plays the animations. Bindings for Animator at the root path target this Animator.
        readonly Animator? _animator;
        readonly MappedGameObjectInfo? _animatorGameObjectInfo;

        private readonly Dictionary<string, MappedGameObjectInfo?> _pathsCache = new();

        public AnimationObjectMapper(GameObject rootGameObject, BeforeGameObjectTree beforeGameObjectTree,
            ObjectMapping objectMapping, Animator? animator = null, BeforeGameObjectTree? animatorBeforeTree = null)
        {
            _rootGameObject = rootGameObject;
            _beforeGameObjectTree = beforeGameObjectTree;
            _objectMapping = objectMapping;
            _animator = animator;
            // The path of the Animator is always the root path regardless of where the Animator is.
            if (animator != null && animatorBeforeTree != null)
                _animatorGameObjectInfo = new MappedGameObjectInfo(objectMapping, "", animatorBeforeTree);
        }

        // Bindings for Animator at the root path, like humanoid muscles or parameters, target the Animator itself
        // even if the root GameObject is not the GameObject of the Animator (Nested Armature).
        private MappedGameObjectInfo? GetGameObjectInfo(string path, Type type) =>
            path == "" && type == typeof(Animator) && _animatorGameObjectInfo != null
                ? _animatorGameObjectInfo
                : GetGameObjectInfo(path);

        // The new path of the component relative to the root. null if it's out of the root.
        private string? NewPathOf(ComponentOrGameObject component) =>
            _animator != null && component.Value == _animator
                ? ""
                : Utils.RelativePath(_rootGameObject.transform, component.transform);

        // null means nothing to map
        private MappedGameObjectInfo? GetGameObjectInfo(string path)
        {
            if (_pathsCache.TryGetValue(path, out var info)) return info;

            var tree = _beforeGameObjectTree.ResolvePath(path);

            if (tree == null)
            {
                info = null;
            }
            else
            {
                var foundGameObject = UnityObjectIDHelper.EntityIdToObject(tree.InstanceId) as GameObject;
                var newPath = foundGameObject != null
                    ? Utils.RelativePath(_rootGameObject.transform, foundGameObject.transform)
                    : null;

                info = new MappedGameObjectInfo(_objectMapping, newPath, tree);
            }

            _pathsCache.Add(path, info);
            return info;
        }

        class MappedGameObjectInfo
        {
            private ObjectMapping _objectMapping;

            readonly BeforeGameObjectTree _tree;

            // null means removed gameObject
            public readonly string? NewPath;

            public MappedGameObjectInfo(ObjectMapping objectMapping, string? newPath, BeforeGameObjectTree tree)
            {
                _objectMapping = objectMapping;
                NewPath = newPath;
                _tree = tree;
            }

            public (EntityId instanceId, ComponentInfo?) GetComponentByType(Type type)
            {
                if (!_tree.ComponentInstanceIdByType.TryGetValue(type, out var instanceId))
                    return (instanceId, null); // Nothing to map
                return (instanceId, _objectMapping.GetComponentMapping(instanceId));
            }
        }

        public string? MapPath(string srcPath, Type type)
        {
            var gameObjectInfo = GetGameObjectInfo(srcPath, type);
            if (gameObjectInfo == null)
                return null; // this means the original GameObject does not exists
            var (instanceId, componentInfo) = gameObjectInfo.GetComponentByType(type);

            if (componentInfo != null)
            {
                var component = new ComponentOrGameObject(UnityObjectIDHelper.EntityIdToObject(componentInfo.MergedInto));
                // there's mapping about component.
                // this means the component is merged or some prop has mapping
                if (!component) return null; // this means removed.

                var newPath = NewPathOf(component);
                if (newPath == null) return null; // this means moved to out of the animator scope

                return newPath;
            }
            else
            {
                // The component is not merged & no prop mapping so process GameObject mapping
                var component = UnityObjectIDHelper.EntityIdToObject(instanceId);
                if (!component) return null; // this means removed

                if (gameObjectInfo.NewPath == null) return null;
                return gameObjectInfo.NewPath;
            }
        }

        private Dictionary<(string, Type, string), (string, Type, string, int)[]?> _bindingCache = new();

        public (string path, Type type, string propertyName, int index)[]? MapBinding(string path, Type type, string propertyName)
        {
            if (_bindingCache.TryGetValue((path, type, propertyName), out var result))
                return result;
            Profiler.BeginSample("MapBindingImpl");
            result = MapBindingImpl(path, type, propertyName);
            Profiler.EndSample();
            _bindingCache.Add((path, type, propertyName), result);
            return result;
        }
        (string path, Type type, string propertyName, int index)[]? MapBindingImpl(string path, Type type, string propertyName)
        {
            var gameObjectInfo = GetGameObjectInfo(path, type);
            if (gameObjectInfo == null)
                return Array.Empty<(string, Type, string, int)>(); // this means the original GameObject does not exists
            var (instanceId, componentInfo) = gameObjectInfo.GetComponentByType(type);

            if (componentInfo != null)
            {
                // there's mapping about component.
                // this means the component is merged or some prop has mapping

                if (componentInfo.PropertyMapping.TryGetValue(propertyName, out var newProp))
                {
                    // if mapped one is exactly same as original, return null
                    if (newProp.AllCopiedTo.Length == 1
                        && gameObjectInfo.NewPath == path
                        && newProp.AllCopiedTo[0].InstanceId == instanceId
                        && newProp.AllCopiedTo[0].Name == propertyName)
                        return null;

                    // there are mapping for property
                    var mappedBindings = new (string path, Type type, string propertyName, int index)[newProp.AllCopiedTo.Length];
                    var copiedToIndex = 0;
                    foreach (var descriptor in newProp.AllCopiedTo)
                    {
                        var component =
                            new ComponentOrGameObject(UnityObjectIDHelper.EntityIdToObject(descriptor.InstanceId));
                        // this means removed.
                        if (!component)
                            continue;

                        var newPath = NewPathOf(component);

                        // this means moved to out of the animator scope
                        // TODO: add warning
                        if (newPath == null)
                        {
                            Debug.LogWarning($"Object is moved to out of path reposition root for path '{path}', object at '{Utils.RelativePath(null, component.transform)}'");
                            return Array.Empty<(string path, Type type, string propertyName, int index)>();
                        }

                        var componentIndex = ComponentIndex(new ComponentOrGameObject(component));
                        var binding = (newPath, descriptor.Type, descriptor.Name, componentIndex);

                        // For Animator component, to toggle `m_Enabled` as a property of `Behavior`,
                        //   we need to toggle `Behaviour.m_Enabled`.
                        if (descriptor.Name == VProp.AnimatorEnabledAsBehavior)
                            binding = (newPath, typeof(Behaviour), "m_Enabled", componentIndex);
                        mappedBindings[copiedToIndex++] = binding;
                    }

                    if (copiedToIndex != mappedBindings.Length)
                        return mappedBindings.AsSpan().Slice(0, copiedToIndex).ToArray();
                    return mappedBindings;
                }
                else
                {
                    var component =
                        new ComponentOrGameObject(UnityObjectIDHelper.EntityIdToObject(componentInfo.MergedInto));
                    if (!component)
                        return Array.Empty<(string path, Type type, string propertyName, int index)>(); // this means removed.

                    var newPath = NewPathOf(component);
                    if (newPath == null)
                        return Array.Empty<(string path, Type type, string propertyName, int index)>(); // this means moved to out of the animator scope
                    if (path == newPath) return null;
                    var componentIndex = ComponentIndex(new ComponentOrGameObject(component));
                    return new[] { (newPath, type, propertyName, componentIndex) };
                }
            }
            else
            {
                // The component is not merged & no prop mapping so process GameObject mapping

                var component = UnityObjectIDHelper.EntityIdToObject(instanceId);
                if (!component)
                {
#if AAO_VRCSDK3_AVATARS
                    // See https://github.com/anatawa12/AvatarOptimizer/issues/1330
                    // Some flying avatar gimmicks use VRCStation to make the Collider for flying.
                    // (Box Collider is not whitelisted for quest avatars)
                    // Therefore, we need to keep animation bindings for BoxCollider (and Collider) if 
                    // the GameObject has VRCStation component.
                    if (type == typeof(BoxCollider) || type == typeof(Collider))
                    {
                        var (stationInstanceId, _) = gameObjectInfo.GetComponentByType(typeof(VRC.SDK3.Avatars.Components.VRCStation));
                        if (UnityObjectIDHelper.EntityIdToObject(stationInstanceId) != null)
                        {
                            goto componentLive;
                        }
                    }
#endif

                    return Array.Empty<(string path, Type type, string propertyName, int)>(); // this means removed
                }
#pragma warning disable CS0164 // This label has not been referenced // for some platform this is not available
                componentLive:;
#pragma warning restore CS0164

                if (gameObjectInfo.NewPath == null) return Array.Empty<(string path, Type type, string propertyName, int)>();
                if (path == gameObjectInfo.NewPath) return null;
                return new[] { (gameObjectInfo.NewPath, type, propertyName, 0) };
            }

            int ComponentIndex(ComponentOrGameObject componentOrGameObject)
            {
                var type = componentOrGameObject.Value.GetType();
                if (type == typeof(GameObject)) return 0; // There is only one GameObject per path
                var components = componentOrGameObject.gameObject.GetComponents(type);
                return Array.IndexOf(components, componentOrGameObject.Value);
            }
        }

        public bool TryGetMappedVrmFirstPersonFlag(string path, out VrmFirstPersonFlag vrmFirstPersonFlag)
        {
            vrmFirstPersonFlag = default;
            var gameObjectInfo = GetGameObjectInfo(path);
            if (gameObjectInfo == null) return false;
            var (_, componentInfo) = gameObjectInfo.GetComponentByType(typeof(Renderer));
            if (componentInfo?.VrmFirstPersonFlag is not { } firstPersonFlag) return false;
            vrmFirstPersonFlag = firstPersonFlag;
            return true;
        }
    }
}

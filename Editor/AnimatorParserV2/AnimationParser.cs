using System;
using System.Collections.Generic;
using System.Linq;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Profiling;
using Object = UnityEngine.Object;

namespace Anatawa12.AvatarOptimizer.AnimatorParsersV2
{
    class AnimationParser
    {
        /// <param name="root">The root GameObject animation paths are relative to</param>
        /// <param name="motion">The motion to parse</param>
        /// <param name="mapping">The mapping of AnimationClips by AnimatorOverrideController</param>
        /// <param name="animator">
        /// ("", typeof(Animator)) needs to resolve to Animator itself, but the Animator may not be on <paramref name="root"/> when it's "Nested Armature".
        /// This parameter provides the Animator instance for ("", typeof(Animator)).
        /// </param>
        internal ImmutableNodeContainer ParseMotion(GameObject root, Motion? motion,
            IReadOnlyDictionary<AnimationClip, AnimationClip> mapping, Animator? animator = null)
        {
            using (ErrorReport.WithContextObject(motion))
                return ParseMotionInner(root, motion, mapping, animator);
        }

        private ImmutableNodeContainer ParseMotionInner(GameObject root, Motion? motion,
            IReadOnlyDictionary<AnimationClip, AnimationClip> mapping, Animator? animator)
        {
            switch (motion)
            {
                case null:
                    return new ImmutableNodeContainer();
                case AnimationClip clip:
                    return GetParsedAnimation(root, mapping.TryGetValue(clip, out var newClip) ? newClip : clip, animator);
                case BlendTree blendTree:
                    return ParseBlendTree(root, blendTree, mapping, animator);
                default:
                    BuildLog.LogError("Unknown Motion Type: {0} in motion {1}", motion.GetType().Name, motion.name);
                    return new ImmutableNodeContainer();
            }
        }

        private ImmutableNodeContainer ParseBlendTree(GameObject root, BlendTree blendTree,
            IReadOnlyDictionary<AnimationClip, AnimationClip> mapping, Animator? animator)
        {
            // for empty tree, return empty container
            if (blendTree.children.Length == 0)
                return new ImmutableNodeContainer();

            // for single child tree, return child
            if (blendTree.children.Length == 1 && blendTree.blendType != BlendTreeType.Direct)
                return ParseMotionInner(root, blendTree.children[0].motion, mapping, animator);

            var children = blendTree.children;

            return NodesMerger.Merge<
                ImmutableNodeContainer, ImmutablePropModNode<FloatValueInfo>, ImmutablePropModNode<ObjectValueInfo>,
                BlendTreeElement<FloatValueInfo>, BlendTreeElement<ObjectValueInfo>,
                ImmutableNodeContainer, ImmutableNodeContainer, ImmutablePropModNode<FloatValueInfo>, 
                ImmutablePropModNode<ObjectValueInfo>,
                BlendTreeMergeProperty
            >(children
                        // As far as I tested, Unity Editor just ignores null motion in BlendTree.
                        // See https://github.com/anatawa12/AvatarOptimizer/discussions/1489#discussioncomment-14211785
                    .Where(x => x.motion != null)
                    .Select(x => ParseMotionInner(root, x.motion, mapping, animator)),
                new BlendTreeMergeProperty(blendTree.blendType));
        }

        internal readonly struct BlendTreeMergeProperty : 
            IMergeProperty1<
                ImmutableNodeContainer, ImmutablePropModNode<FloatValueInfo>, ImmutablePropModNode<ObjectValueInfo>,
                BlendTreeElement<FloatValueInfo>, BlendTreeElement<ObjectValueInfo>,
                ImmutableNodeContainer, ImmutableNodeContainer, ImmutablePropModNode<FloatValueInfo>,
                ImmutablePropModNode<ObjectValueInfo>
            >
        {
            private readonly BlendTreeType _blendType;

            public BlendTreeMergeProperty(BlendTreeType blendType)
            {
                _blendType = blendType;
            }

            public ImmutableNodeContainer CreateContainer() => new();
            public ImmutableNodeContainer GetContainer(ImmutableNodeContainer source) => source;

            public BlendTreeElement<FloatValueInfo> GetIntermediate(ImmutableNodeContainer source,
                ImmutablePropModNode<FloatValueInfo> node, int index) => new BlendTreeElement<FloatValueInfo>(index, node);

            public BlendTreeElement<ObjectValueInfo> GetIntermediate(ImmutableNodeContainer source,
                ImmutablePropModNode<ObjectValueInfo> node, int index) => new BlendTreeElement<ObjectValueInfo>(index, node);

            public ImmutablePropModNode<FloatValueInfo> MergeNode(List<BlendTreeElement<FloatValueInfo>> nodes, int sourceCount) =>
                new BlendTreeNode<FloatValueInfo>(nodes, _blendType, partial: nodes.Count != sourceCount);

            public ImmutablePropModNode<ObjectValueInfo> MergeNode(List<BlendTreeElement<ObjectValueInfo>> nodes, int sourceCount) =>
                new BlendTreeNode<ObjectValueInfo>(nodes, _blendType, partial: nodes.Count != sourceCount);
        }

        // The result that does not depend on the Animator is cached with (root, null, false, clip), and shared between Animators with the same root.
        // The result that depends on the Animator is cached with (root, animator, true, clip).
        private readonly Dictionary<(GameObject root, Animator? animator, bool animatorUsed, AnimationClip clip),
            ImmutableNodeContainer> _parsedAnimationCache = new();

        internal ImmutableNodeContainer GetParsedAnimation(GameObject root, AnimationClip? clip, Animator? animator = null)
        {
            if (clip == null) return new ImmutableNodeContainer();
            if (_parsedAnimationCache.TryGetValue((root, null, false, clip), out var parsed)) return parsed;
            if (_parsedAnimationCache.TryGetValue((root, animator, true, clip), out parsed)) return parsed;
            parsed = ParseAnimation(root, clip, animator, out var animatorUsed);
            _parsedAnimationCache.Add((root, animatorUsed ? animator : null, animatorUsed, clip), parsed);
            return parsed;
        }

        private static Object? GetAnimatedObject(GameObject root, Animator? animator, EditorCurveBinding binding, 
            AnimationClip clip, ref bool animatorUsed)
        {
            if (binding.path == "" && binding.type == typeof(Animator))
            {
                animatorUsed = true;
                if (animator != null) return animator;
            }
            return Utils.GetAnimatedObject(root, binding, clip);
        }

        public static ImmutableNodeContainer ParseAnimation(GameObject root, AnimationClip clip) =>
            ParseAnimation(root, clip, null, out _);

        public static ImmutableNodeContainer ParseAnimation(GameObject root, AnimationClip clip, Animator? animator, out bool animatorUsed)
        {
            animatorUsed = false;
            Profiler.BeginSample("ParseAnimation");
            var nodes = new ImmutableNodeContainer();

            AnimationClip? additiveReferenceClip;
            // in seconds
            float additiveReferenceFrame;

            {
                var settings = AnimationUtility.GetAnimationClipSettings(clip);
                if (settings.hasAdditiveReferencePose)
                {
                    additiveReferenceClip = settings.additiveReferencePoseClip;
                    additiveReferenceFrame = settings.additiveReferencePoseTime;
                }
                else
                {
                    additiveReferenceClip = null;
                    additiveReferenceFrame = 0;
                }
            }

            Profiler.BeginSample("ParseAnimation.GetCurveBindings");
            var floatBindings = AnimationUtility.GetCurveBindings(clip);
            Profiler.EndSample();
            Profiler.BeginSample("AnimationParser.ProcessFloatNodes");
            foreach (var binding in floatBindings)
            {
                var obj = GetAnimatedObject(root, animator, binding, clip, ref animatorUsed);
                if (obj == null)
                {
                    if (Tracing.IsEnabled(TracingArea.AnimatorParser))
                    {
                        var go = Utils.ResolveAnimationPath(root.transform, binding.path);
                        Tracing.Trace(TracingArea.AnimatorParser,
                            $"In {clip.name}: '{binding.path}'.({binding.type.FullName}).'{binding.propertyName}' " +
                            $"(float curve) is animated but target object is not found. " +
                            $"(Target object {(go == null ? "not found" : "found")})");
                    }
                    continue;
                }
                var componentOrGameObject = obj is Component component ? (ComponentOrGameObject)component
                    : obj is GameObject gameObject ? (ComponentOrGameObject)gameObject
                    : throw new InvalidOperationException($"unexpected animated object: {obj} ({obj.GetType().Name}");

                var propertyName = binding.propertyName;
                // For Animator component, to toggle `m_Enabled` as a property of `Behavior`, 
                //  we have to use `Behavior.m_Enabled` instead if `Animator.m_Enabled` so we store as different property name.
                if (binding.type == typeof(Behaviour) && propertyName == "m_Enabled")
                    propertyName = Props.EnabledFor(obj);

                var node = FloatAnimationCurveNode.Create(clip, binding, additiveReferenceClip, additiveReferenceFrame);
                nodes.Set(componentOrGameObject, propertyName, node);
            }
            Profiler.EndSample();

            Profiler.BeginSample("ParseAnimation.GetObjectReferenceCurveBindings");
            var objectBindings = AnimationUtility.GetObjectReferenceCurveBindings(clip);
            Profiler.EndSample();
            Profiler.BeginSample("ProcessObjectNodes");
            foreach (var binding in objectBindings)
            {
                var obj = GetAnimatedObject(root, animator, binding, clip, ref animatorUsed);
                if (obj == null)
                {
                    if (Tracing.IsEnabled(TracingArea.AnimatorParser))
                    {
                        var go = Utils.ResolveAnimationPath(root.transform, binding.path);
                        Tracing.Trace(TracingArea.AnimatorParser,
                            $"In {clip.name}: '{binding.path}'.({binding.type.FullName}).'{binding.propertyName}' " +
                            $"(object curve) is animated but target object is not found. " +
                            $"(Target object {(go == null ? "not found" : "found")})");
                    }
                    continue;
                }
                var componentOrGameObject = obj is Component component ? (ComponentOrGameObject)component
                    : obj is GameObject gameObject ? (ComponentOrGameObject)gameObject
                    : throw new InvalidOperationException($"unexpected animated object: {obj} ({obj.GetType().Name}");

                var node = ObjectAnimationCurveNode.Create(clip, binding);
                if (node == null) continue;
                nodes.Set(componentOrGameObject, binding.propertyName, node);
            }
            Profiler.EndSample();

            Profiler.EndSample();
            return nodes;
        }
    }

}

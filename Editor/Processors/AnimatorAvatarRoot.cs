using System;
using System.Collections.Generic;
using System.Reflection;
using Anatawa12.AvatarOptimizer.ndmf;
using nadena.dev.ndmf;
using UnityEngine;

namespace Anatawa12.AvatarOptimizer.Processors
{
    /// <summary>
    /// Holds the avatarRoot of each Animator at the beginning of Avatar Optimizer.
    ///
    /// Unity binds animation curves relative to <see cref="Animator.avatarRoot"/>.
    /// In most cases, it is transform of Animator itself, but it can be some descendant transform when it's "Nested Armature".
    /// We must respect the avatarRoot for resolving animations paths and keep avatar root transform as-is.
    /// </summary>
    internal class AnimatorAvatarRootState
    {
        private Dictionary<Animator, Transform>? _avatarRoots;

        public IEnumerable<KeyValuePair<Animator, Transform>> AvatarRoots =>
            _avatarRoots ?? (IEnumerable<KeyValuePair<Animator, Transform>>)System.Array.Empty<KeyValuePair<Animator, Transform>>();

        public void Fetch(GameObject avatarRoot)
        {
            _avatarRoots = new Dictionary<Animator, Transform>();
            foreach (var animator in avatarRoot.GetComponentsInChildren<Animator>(true))
                _avatarRoots[animator] = AnimatorAvatarRootUtils.ComputeAvatarRoot(animator);
        }

        public Transform GetBindingRoot(Animator animator)
        {
            // Not fetched: used outside the build (e.g. debug tools). Use the value Unity currently has.
            if (_avatarRoots == null) return AnimatorAvatarRootUtils.CurrentAvatarRoot(animator);
            if (_avatarRoots.TryGetValue(animator, out var root) && root != null) return root;
            return animator.transform;
        }

        /// <summary>
        /// Returns the avatarRoot captured at the beginning of Avatar Optimizer.
        /// The returned transform may be destroyed.
        /// </summary>
        public bool TryGetCaptured(Animator animator, out Transform captured)
        {
            if (_avatarRoots != null && _avatarRoots.TryGetValue(animator, out var root))
            {
                captured = root;
                return true;
            }
            captured = null!;
            return false;
        }
    }

    internal static class AnimatorAvatarRootUtils
    {
        // Animator.Rebind() is Rebind(writeDefaultValues: true), which may alter animated properties.
        // We must use Rebind(writeDefaultValues: false).
        private static readonly MethodInfo? RebindMethod = typeof(Animator).GetMethod("Rebind",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, new[] { typeof(bool) }, null);

        public static Transform CurrentAvatarRoot(Animator animator)
        {
            // avatarRoot returns animator.transform in most cases, but it might not in rare case.
            var root = animator.avatarRoot;
            return root != null ? root : animator.transform;
        }

        public static Transform ComputeAvatarRoot(Animator animator)
        {
            if (RebindMethod == null) throw new Exception("AAO Bug: Rebind(bool) not found");

            // Unity caches avatarRoot and recomputes it on Rebind and Rebind does nothing if the GameObject is not active in hierarchy.
            // So we activate the GameObject temporarily and Rebind.
            using (Utils.TemporaryActivateInHierarchy(animator.gameObject))
            {
                RebindMethod.Invoke(animator, new object[] { false });
                return CurrentAvatarRoot(animator);
            }
        }
    }

    internal class FetchAnimatorAvatarRootPass : Pass<FetchAnimatorAvatarRootPass>
    {
        public override string DisplayName => "Fetch Animator Avatar Root";

        protected override void Execute(BuildContext context)
        {
            if (!context.GetState<AAOEnabled>().Enabled) return;
            context.GetState<AnimatorAvatarRootState>().Fetch(context.AvatarRootObject);
        }
    }

    /// <summary>
    /// Checks Avatar Optimizer did not change the avatarRoot of animators.
    /// </summary>
    internal class ValidateAnimatorAvatarRootPass : Pass<ValidateAnimatorAvatarRootPass>
    {
        public override string DisplayName => "Validate Animator Avatar Root";

        protected override void Execute(BuildContext context)
        {
            if (!context.GetState<AAOEnabled>().Enabled) return;

            foreach (var (animator, originalRoot) in context.GetState<AnimatorAvatarRootState>().AvatarRoots)
            {
                if (animator == null) continue; // removed animator
                if (originalRoot != null && AnimatorAvatarRootUtils.ComputeAvatarRoot(animator) == originalRoot)
                    continue;
                BuildLog.LogWarning("AnimatorAvatarRoot:changed", animator);
            }
        }
    }
}

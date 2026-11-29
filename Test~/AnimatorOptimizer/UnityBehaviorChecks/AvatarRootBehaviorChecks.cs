using System.Collections;
using Anatawa12.AvatarOptimizer.Processors;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Anatawa12.AvatarOptimizer.Test.AnimatorOptimizer
{
    /// <summary>
    /// Checks for Unity's behavior about <see cref="Animator.avatarRoot"/>, and AAO's computation of it.
    /// </summary>
    public class AvatarRootBehaviorChecks
    {
        // AnimatorObject (Animator) / Model / Armature / Hips, with the avatar built from Model
        //
        // AnimatorObject
        //  `- Model - Avatar asset's root
        //      `- Armature
        //          `- Hips
        private static (Animator animator, GameObject model, GameObject armature) CreateNestedArmature()
        {
            var animatorObject = new GameObject("AnimatorObject");
            var model = Utils.NewGameObject("Model", animatorObject.transform);
            var armature = Utils.NewGameObject("Armature", model.transform);
            Utils.NewGameObject("Hips", armature.transform);
            var animator = animatorObject.AddComponent<Animator>();
            animator.avatar = AvatarBuilder.BuildGenericAvatar(model, "");
            return (animator, model, armature);
        }

        [Test]
        public void NotNestedArmature()
        {
            var animatorObject = new GameObject("AnimatorObject");
            var armature = Utils.NewGameObject("Armature", animatorObject.transform);
            Utils.NewGameObject("Hips", armature.transform);
            var animator = animatorObject.AddComponent<Animator>();
            animator.avatar = AvatarBuilder.BuildGenericAvatar(animatorObject, "");

            Assert.That(animator.avatarRoot, Is.EqualTo(animatorObject.transform));
        }

        [Test]
        public void NestedArmature()
        {
            var (animator, model, _) = CreateNestedArmature();

            Assert.That(animator.avatarRoot, Is.EqualTo(model.transform));
            Assert.That(AnimatorAvatarRootUtils.ComputeAvatarRoot(animator), Is.EqualTo(animator.transform));
        }

        [Test]
        public void ComputeAvatarRootWhenNestedArmatureBecomesNotNested()
        {
            var (animator, model, armature) = CreateNestedArmature();
            Assert.That(animator.avatarRoot, Is.EqualTo(model.transform));

            armature.transform.parent = animator.transform;

            Assert.That(AnimatorAvatarRootUtils.ComputeAvatarRoot(animator), Is.EqualTo(animator.transform));
        }

        [Test]
        public void ComputeAvatarRootWhenBecomesNestedArmature()
        {
            var animatorObject = new GameObject("AnimatorObject");
            var armature = Utils.NewGameObject("Armature", animatorObject.transform);
            Utils.NewGameObject("Hips", armature.transform);
            var animator = animatorObject.AddComponent<Animator>();
            animator.avatar = AvatarBuilder.BuildGenericAvatar(animatorObject, "");
            Assert.That(animator.avatarRoot, Is.EqualTo(animatorObject.transform));

            var model = Utils.NewGameObject("Model", animatorObject.transform);
            armature.transform.parent = model.transform;

            Assert.That(AnimatorAvatarRootUtils.ComputeAvatarRoot(animator), Is.EqualTo(model.transform));
        }

        [Test]
        public void ComputeAvatarRootWhenNestRootIsChanged()
        {
            var (animator, model, armature) = CreateNestedArmature();
            Assert.That(animator.avatarRoot, Is.EqualTo(model.transform));

            var anotherModel = Utils.NewGameObject("AnotherModel", animator.transform);
            armature.transform.parent = anotherModel.transform;

            Assert.That(AnimatorAvatarRootUtils.ComputeAvatarRoot(animator), Is.EqualTo(anotherModel.transform));
        }

        /// <summary>
        /// Generic animation curves are bound relative to the avatarRoot, not the GameObject of the Animator.
        /// </summary>
        [UnityTest]
        public IEnumerator GenericCurvesAreBoundRelativeToAvatarRoot()
        {
            yield return new EnterPlayMode();

            var animatorObject = new GameObject("AnimatorObject");
            var model = Utils.NewGameObject("Model", animatorObject.transform);
            var relativeToAvatarRoot = Utils.NewGameObject("RelativeToAvatarRoot", model.transform);
            var relativeToAnimator = Utils.NewGameObject("RelativeToAnimator", model.transform);
            var animator = animatorObject.AddComponent<Animator>();
            animator.avatar = AvatarBuilder.BuildGenericAvatar(model, "");
            Assert.That(animator.avatarRoot, Is.EqualTo(model.transform));

            animator.runtimeAnimatorController = new AnimatorControllerBuilder("Controller")
                .AddLayer("Base", layer => layer
                    .NewClipState("Disable", clip => clip
                        .AddPropertyBinding("RelativeToAvatarRoot", typeof(GameObject), "m_IsActive",
                            AnimationCurve.Constant(0, 1, 0))
                        .AddPropertyBinding("Model/RelativeToAnimator", typeof(GameObject), "m_IsActive",
                            AnimationCurve.Constant(0, 1, 0))))
                .Build();

            // Run one frame
            yield return null;

            Assert.That(relativeToAvatarRoot.activeSelf, Is.False);
            Assert.That(relativeToAnimator.activeSelf, Is.True);

            yield return new ExitPlayMode();
        }
    }
}

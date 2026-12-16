using System.Linq;
using Anatawa12.AvatarOptimizer.AnimatorParsersV2;
using NUnit.Framework;
using UnityEngine;

namespace Anatawa12.AvatarOptimizer.Test.AnimatorParserTest
{
    // Tests for parsing animations of the Animator with "Nested Armature",
    // where the root of animation paths is a descendant of the Animator.
    public class NestedArmatureAnimationTest
    {
        // AnimatorObject (Animator) / Model / Target, the root of animation paths is Model
        private static (Animator animator, GameObject model, GameObject target) CreateNestedArmature()
        {
            var animatorObject = new GameObject("AnimatorObject");
            var animator = animatorObject.AddComponent<Animator>();
            var model = Utils.NewGameObject("Model", animatorObject.transform);
            var target = Utils.NewGameObject("Target", model.transform);
            return (animator, model, target);
        }

        private static AnimationClip ClipWithAnimatorBinding() => new AnimationClipBuilder("clip")
            .AddPropertyBinding("", typeof(Animator), "RootT.x", AnimationCurve.Constant(0, 1, 1))
            .AddPropertyBinding("Target", typeof(GameObject), "m_IsActive", AnimationCurve.Constant(0, 1, 0))
            .Build();

        private static AnimationClip ClipWithoutAnimatorBinding() => new AnimationClipBuilder("clip")
            .AddPropertyBinding("Target", typeof(GameObject), "m_IsActive", AnimationCurve.Constant(0, 1, 0))
            .Build();

        // Bindings for Animator at the root path target the Animator even if the root is not the Animator's GameObject
        [Test]
        public void AnimatorBindingAtRootPathOfNestedArmature()
        {
            var (animator, model, target) = CreateNestedArmature();
            var parser = new AnimationParser();

            var parsed = parser.ParseMotion(model, ClipWithAnimatorBinding(),
                Utils.EmptyDictionary<AnimationClip, AnimationClip>(), animator);

            Assert.That(parsed.FloatNodes.Keys, Is.EquivalentTo(new[]
            {
                ((ComponentOrGameObject)animator, "RootT.x"),
                ((ComponentOrGameObject)target, "m_IsActive"),
            }));
        }

        // Without the Animator, the Animator binding is resolved relative to the root (previous behavior)
        [Test]
        public void AnimatorBindingAtRootPathOfNestedArmatureWithoutAnimator()
        {
            var (_, model, target) = CreateNestedArmature();
            var parser = new AnimationParser();

            var parsed = parser.ParseMotion(model, ClipWithAnimatorBinding(),
                Utils.EmptyDictionary<AnimationClip, AnimationClip>());

            Assert.That(parsed.FloatNodes.Keys, Is.EquivalentTo(new[]
            {
                ((ComponentOrGameObject)target, "m_IsActive"),
            }));
        }

        // The parsed result depends on the Animator if the clip has bindings for Animator at the root path
        [Test]
        public void ParsedAnimationWithAnimatorBindingIsCachedPerAnimator()
        {
            var (animator, model, _) = CreateNestedArmature();
            var anotherAnimator = Utils.NewGameObject("AnotherAnimatorObject", animator.transform)
                .AddComponent<Animator>();
            var clip = ClipWithAnimatorBinding();
            var parser = new AnimationParser();

            var withoutAnimator = parser.GetParsedAnimation(model, clip);
            var parsed = parser.GetParsedAnimation(model, clip, animator);
            var anotherParsed = parser.GetParsedAnimation(model, clip, anotherAnimator);

            Assert.That(withoutAnimator.FloatNodes.Keys.Select(x => x.Item1),
                Has.No.Member((ComponentOrGameObject)animator));
            Assert.That(parsed.FloatNodes.Keys, Has.Member(((ComponentOrGameObject)animator, "RootT.x")));
            Assert.That(anotherParsed.FloatNodes.Keys, Has.Member(((ComponentOrGameObject)anotherAnimator, "RootT.x")));
            Assert.That(parser.GetParsedAnimation(model, clip, animator), Is.SameAs(parsed));
        }

        // The parsed result does not depend on the Animator so it is shared between Animators
        [Test]
        public void ParsedAnimationWithoutAnimatorBindingIsShared()
        {
            var (animator, model, _) = CreateNestedArmature();
            var anotherAnimator = Utils.NewGameObject("AnotherAnimatorObject", animator.transform)
                .AddComponent<Animator>();
            var clip = ClipWithoutAnimatorBinding();
            var parser = new AnimationParser();

            var parsed = parser.GetParsedAnimation(model, clip, animator);

            Assert.That(parser.GetParsedAnimation(model, clip, anotherAnimator), Is.SameAs(parsed));
            Assert.That(parser.GetParsedAnimation(model, clip), Is.SameAs(parsed));
        }
    }
}

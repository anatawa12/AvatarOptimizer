using Anatawa12.AvatarOptimizer.Processors.AnimatorOptimizer;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Anatawa12.AvatarOptimizer.Test.AnimatorOptimizer
{
    public class AnyStateToEntryExitTest : AnimatorOptimizerTestBase
    {
        private AnimatorOptimizerState _state = new AnimatorOptimizerState();

        // This basically animates BlendShapes, which we can determine if they are no-op or not
        [Test]
        public void HaolanGestureFace()
        {
            var controller = LoadCloneAnimatorController("HAOLAN-GestureFace");
            controller.name = "HAOLAN-GestureFace.converted";
            AnyStateToEntryExit.Execute(_state, new AOAnimatorController(controller));
            var except = LoadAnimatorController("HAOLAN-GestureFace.converted");
            RecursiveCheckEquals(except, controller);
        }
        
        // This animates Humanoid bones (Animator parameters), which we cannot determine if they are no-op or not 
        [Test]
        public void HaolanGestureHand()
        {
            var controller = LoadCloneAnimatorController("HAOLAN-GestureHand");
            controller.name = "HAOLAN-GestureHand.converted";
            AnyStateToEntryExit.Execute(_state, new AOAnimatorController(controller));
            var except = LoadAnimatorController("HAOLAN-GestureHand.converted");
            RecursiveCheckEquals(except, controller);
        }

        // RIS Initialized state will have no motion so no-op check fails.
        // therefore, Initialize layer will not be converted  
        [Test]
        public void RISNoRoot()
        {
            var controller = LoadCloneAnimatorController("RIS-Test");
            controller.name = "RIS-Test.converted.noroot";
            AnyStateToEntryExit.Execute(_state, new AOAnimatorController(controller));
            var except = LoadAnimatorController("RIS-Test.converted.noroot");
            RecursiveCheckEquals(except, controller);
        }

        // RIS Initialized state will have no motion so no-op check fails.
        // therefore, Initialize layer will not be converted  
        [Test]
        public void RISWithRoot()
        {
            var controller = LoadCloneAnimatorController("RIS-Test");
            var root = LoadPrefab("RIS-Test");
            controller.name = "RIS-Test.converted.withroot";
            AnyStateToEntryExit.Execute(_state, new AOAnimatorController(controller, root));
            var except = LoadAnimatorController("RIS-Test.converted.withroot");
            RecursiveCheckEquals(except, controller);
        }

        // A WD=off layer with two states switched by AnyState transitions with a bool parameter.
        // The layer can be converted if the default state is no-op for the avatar.
        private static AnimatorController CreateAnyStateLayer(AnimationClip defaultClip)
        {
            var controller = new AnimatorController();
            controller.AddParameter("Param", AnimatorControllerParameterType.Bool);
            var stateMachine = new AnimatorStateMachine { name = "Layer" };
            controller.AddLayer(new AnimatorControllerLayer { name = "Layer", defaultWeight = 1, stateMachine = stateMachine });

            var defaultState = stateMachine.AddState("Default");
            defaultState.writeDefaultValues = false;
            defaultState.motion = defaultClip;
            var otherState = stateMachine.AddState("Other");
            otherState.writeDefaultValues = false;
            otherState.motion = new AnimationClip { name = "Other" };
            stateMachine.defaultState = defaultState;

            var toDefault = stateMachine.AddAnyStateTransition(defaultState);
            toDefault.AddCondition(AnimatorConditionMode.IfNot, 0, "Param");
            toDefault.canTransitionToSelf = false;
            var toOther = stateMachine.AddAnyStateTransition(otherState);
            toOther.AddCondition(AnimatorConditionMode.If, 0, "Param");
            toOther.canTransitionToSelf = false;

            return controller;
        }

        // control case of the next test: the binding to the object not exists is no-op so the layer is converted
        [Test]
        public void NoOpBindingInDefaultStateIsConverted()
        {
            var root = new GameObject("Model");
            var controller = CreateAnyStateLayer(new AnimationClipBuilder("Default")
                .AddPropertyBinding("NotExists", typeof(GameObject), "m_IsActive", AnimationCurve.Constant(0, 1, 0))
                .Build());

            AnyStateToEntryExit.Execute(_state, new AOAnimatorController(controller, root));

            Assert.That(controller.layers[0].stateMachine.entryTransitions, Is.Not.Empty);
        }

        // With "Nested Armature", the root of animation paths does not have Animator, but bindings for Animator at
        // the root path target the Animator, which we cannot determine if they are no-op or not.
        [Test]
        public void AnimatorBindingAtRootPathOfNestedArmatureIsNotNoOp()
        {
            var root = new GameObject("Model");
            var controller = CreateAnyStateLayer(new AnimationClipBuilder("Default")
                .AddPropertyBinding("", typeof(Animator), "Param", AnimationCurve.Constant(0, 1, 1))
                .Build());

            AnyStateToEntryExit.Execute(_state, new AOAnimatorController(controller, root));

            Assert.That(controller.layers[0].stateMachine.entryTransitions, Is.Empty);
        }
    }
}

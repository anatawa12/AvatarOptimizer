#if AAO_VRCSDK3_AVATARS
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor.Animations;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Dynamics.PhysBone.Components;

namespace Anatawa12.AvatarOptimizer.Test.E2E
{
    public class PhysBoneEndpointCompositionTest
    {
        // Related to https://github.com/anatawa12/AvatarOptimizer/issues/1734
        [TestCase(false)]
        [TestCase(true)]
        public void MergeTargetDoesNotCreatePlaceholder(bool traceAndOptimize)
        {
            var avatar = TestUtils.NewAvatar();
            TestUtils.SetFxLayer(avatar, new AnimatorController());
            var hierarchy = avatar.AddChild("PBHierarchy");
            var pb1 = NewChain(hierarchy, "PB1", out var end1);
            var pb2 = NewChain(hierarchy, "PB2", out var end2);
            var target = avatar.AddChild("MergeTarget");
            var merge = target.AddComponent<MergePhysBone>();
            merge.componentsSet.AddRange(new[] { pb1, pb2 });
            merge.endpointPositionConfig.@override = MergePhysBone.EndPointPositionConfigStruct.Override.Copy;

            target.AddComponent<ReplaceEndBoneWithEndpointPosition>();
            Assert.That(target.GetComponents<VRCPhysBone>(), Is.Empty, "No placeholder PhysBone should be created");

            if (traceAndOptimize)
            {
                var trace = avatar.AddComponent<TraceAndOptimize>();
                trace.removeUnusedObjects = false;
            }

            LogTestUtility.Test(_ => AvatarProcessor.ProcessAvatar(avatar));

            Assert.That(avatar.GetComponentsInChildren<VRCPhysBone>(true).Length, Is.EqualTo(1));
            var result = target.GetComponent<VRCPhysBone>();
            Assert.That(result.endpointPosition, Is.EqualTo(Vector3.up));
            Assert.That(result.ignoreTransforms, Has.Member(end1).And.Member(end2));
            Assert.That(pb1 == null && pb2 == null, Is.True);
        }

        [Test]
        public void MergeSourceMarkerDoesNotPreventSourceDeletion()
        {
            var avatar = TestUtils.NewAvatar();
            TestUtils.SetFxLayer(avatar, new AnimatorController());
            var hierarchy = avatar.AddChild("PBHierarchy");
            var pb1 = NewChain(hierarchy, "PB1", out _);
            var pb2 = NewChain(hierarchy, "PB2", out _);
            pb1.gameObject.AddComponent<ReplaceEndBoneWithEndpointPosition>();
            var target = avatar.AddChild("MergeTarget");
            var merge = target.AddComponent<MergePhysBone>();
            merge.componentsSet.AddRange(new[] { pb1, pb2 });
            merge.endpointPositionConfig.@override = MergePhysBone.EndPointPositionConfigStruct.Override.Copy;

            LogTestUtility.Test(scope =>
            {
                AvatarProcessor.ProcessAvatar(avatar);
                scope.ExpectError(ErrorSeverity.NonFatal, "ReplaceEndBoneWithEndpointPosition:validation:mergeSource");
            });

            Assert.That(avatar.GetComponentsInChildren<VRCPhysBone>(true).Length, Is.EqualTo(1));
            Assert.That(pb1 == null && pb2 == null, Is.True);
            // A partial source instruction must not implicitly affect the entire merged PhysBone.
            Assert.That(target.GetComponent<VRCPhysBone>().endpointPosition, Is.EqualTo(Vector3.zero));
        }

        [Test]
        public void SourceMarkerStillAppliesToPhysBoneThatRemainsOnSameGameObject()
        {
            var avatar = TestUtils.NewAvatar();
            TestUtils.SetFxLayer(avatar, new AnimatorController());
            var hierarchy = avatar.AddChild("PBHierarchy");
            var pb1 = NewChain(hierarchy, "PB1", out _);
            var pb2 = NewChain(hierarchy, "PB2", out _);
            var remaining = NewChain(hierarchy, "PB3", out var remainingEnd, pb1.gameObject);
            pb1.gameObject.AddComponent<ReplaceEndBoneWithEndpointPosition>();
            var target = avatar.AddChild("MergeTarget");
            var merge = target.AddComponent<MergePhysBone>();
            merge.componentsSet.AddRange(new[] { pb1, pb2 });
            merge.endpointPositionConfig.@override = MergePhysBone.EndPointPositionConfigStruct.Override.Copy;

            LogTestUtility.Test(scope =>
            {
                AvatarProcessor.ProcessAvatar(avatar);
                scope.ExpectError(ErrorSeverity.NonFatal, "ReplaceEndBoneWithEndpointPosition:validation:mergeSource");
            });

            Assert.That(pb1 == null && pb2 == null, Is.True);
            Assert.That(avatar.GetComponentsInChildren<VRCPhysBone>(true).Length, Is.EqualTo(2));
            Assert.That(remaining.endpointPosition, Is.EqualTo(Vector3.up));
            Assert.That(remaining.ignoreTransforms, Has.Member(remainingEnd));
            Assert.That(target.GetComponent<VRCPhysBone>().endpointPosition, Is.EqualTo(Vector3.zero));
        }

        [Test]
        public void AutomaticMergeDoesNotConsumeExplicitMergeSources()
        {
            var avatar = TestUtils.NewAvatar();
            TestUtils.SetFxLayer(avatar, new AnimatorController());
            var hierarchy = avatar.AddChild("PBHierarchy");
            var pb1 = NewChain(hierarchy, "PB1", out _);
            var pb2 = NewChain(hierarchy, "PB2", out _);
            var remaining = NewChain(hierarchy, "PB3", out _);
            var target = avatar.AddChild("MergeTarget");
            var merge = target.AddComponent<MergePhysBone>();
            merge.componentsSet.AddRange(new[] { pb1, pb2 });
            merge.endpointPositionConfig.@override = MergePhysBone.EndPointPositionConfigStruct.Override.Copy;
            target.AddComponent<ReplaceEndBoneWithEndpointPosition>();
            var trace = avatar.AddComponent<TraceAndOptimize>();
            trace.removeUnusedObjects = false;
            trace.debugOptions.skipReplaceEndBoneWithEndpointPosition = true;

            LogTestUtility.Test(_ => AvatarProcessor.ProcessAvatar(avatar));

            Assert.That(avatar.GetComponentsInChildren<VRCPhysBone>(true).Length, Is.EqualTo(2));
            Assert.That(target.GetComponent<VRCPhysBone>().endpointPosition, Is.EqualTo(Vector3.up));
            Assert.That(remaining != null, Is.True, "Automatic merge must not absorb the explicitly reserved sources and recreate an unrelated PhysBone");
            Assert.That(remaining.endpointPosition, Is.EqualTo(Vector3.zero));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AutoMergePreservesExplicitEndpointReplacement(bool explicitReplacement)
        {
            var avatar = TestUtils.NewAvatar();
            TestUtils.SetFxLayer(avatar, new AnimatorController());
            var hierarchy = avatar.AddChild("PBHierarchy");
            var pb1 = NewChain(hierarchy, "PB1", out _);
            var pb2 = NewChain(hierarchy, "PB2", out _);
            if (explicitReplacement)
                pb1.gameObject.AddComponent<ReplaceEndBoneWithEndpointPosition>();

            var trace = avatar.AddComponent<TraceAndOptimize>();
            trace.removeUnusedObjects = false;
            trace.debugOptions.skipReplaceEndBoneWithEndpointPosition = true;

            LogTestUtility.Test(_ => AvatarProcessor.ProcessAvatar(avatar));
            Assert.That(avatar.GetComponentsInChildren<VRCPhysBone>(true).Length,
                Is.EqualTo(explicitReplacement ? 2 : 1));
            if (explicitReplacement)
            {
                Assert.That(pb1.endpointPosition, Is.EqualTo(Vector3.up));
                Assert.That(pb2.endpointPosition, Is.EqualTo(Vector3.zero));
            }
        }

        private static VRCPhysBone NewChain(GameObject parent, string name, out Transform end, GameObject owner = null)
        {
            var root = parent.AddChild(name);
            var middle = root.AddChild("Middle", localPosition: Vector3.up);
            end = middle.AddChild("End", localPosition: Vector3.up).transform;
            var pb = (owner ? owner : root).AddComponent<VRCPhysBone>();
            if (owner) pb.rootTransform = root.transform;
            pb.multiChildType = VRCPhysBoneBase.MultiChildType.Ignore;
            pb.allowGrabbing = VRCPhysBoneBase.AdvancedBool.False;
            pb.parameter = "";
            return pb;
        }

    }
}

#endif

#if AAO_VRCSDK3_AVATARS
using System.Linq;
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

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void MergeSourceMarkerDoesNotPreventSourceDeletion(int markedSources)
        {
            var avatar = TestUtils.NewAvatar();
            TestUtils.SetFxLayer(avatar, new AnimatorController());
            var hierarchy = avatar.AddChild("PBHierarchy");
            var pb1 = NewChain(hierarchy, "PB1", out _);
            var pb2 = NewChain(hierarchy, "PB2", out _);
            if ((markedSources & 1) != 0)
                pb1.gameObject.AddComponent<ReplaceEndBoneWithEndpointPosition>();
            if ((markedSources & 2) != 0)
                pb2.gameObject.AddComponent<ReplaceEndBoneWithEndpointPosition>();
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

        [TestCase(false)]
        [TestCase(true)]
        public void MergeTargetKeepsAnExistingPhysBone(bool independentChain)
        {
            var avatar = TestUtils.NewAvatar();
            TestUtils.SetFxLayer(avatar, new AnimatorController());
            var hierarchy = avatar.AddChild("PBHierarchy");
            var pb1 = NewChain(hierarchy, "PB1", out var end1);
            var pb2 = NewChain(hierarchy, "PB2", out var end2);
            var target = avatar.AddChild("MergeTarget");
            // An older version could have added an empty component here. An existing
            // component may also be intentional, so do not attempt automatic removal.
            Transform localEnd = null;
            var existing = independentChain
                ? NewChain(avatar.AddChild("LocalHierarchy"), "Local", out localEnd, target)
                : target.AddComponent<VRCPhysBone>();
            var merge = target.AddComponent<MergePhysBone>();
            merge.componentsSet.AddRange(new[] { pb1, pb2 });
            merge.endpointPositionConfig.@override = MergePhysBone.EndPointPositionConfigStruct.Override.Copy;
            target.AddComponent<ReplaceEndBoneWithEndpointPosition>();

            LogTestUtility.Test(_ => AvatarProcessor.ProcessAvatar(avatar));

            var results = target.GetComponents<VRCPhysBone>();
            Assert.That(results.Length, Is.EqualTo(2));
            Assert.That(results, Has.Member(existing));
            var merged = results.Single(pb => pb != existing);
            Assert.That(merged.endpointPosition, Is.EqualTo(Vector3.up));
            Assert.That(merged.ignoreTransforms, Has.Member(end1).And.Member(end2));
            Assert.That(existing.endpointPosition, Is.EqualTo(independentChain ? Vector3.up : Vector3.zero));
            if (independentChain)
                Assert.That(existing.ignoreTransforms, Has.Member(localEnd));
        }

        [TestCase("Copy")]
        [TestCase("Override")]
        [TestCase("Clear")]
        public void MergeTargetRespectsExistingEndpointPosition(string mode)
        {
            var avatar = TestUtils.NewAvatar();
            TestUtils.SetFxLayer(avatar, new AnimatorController());
            var hierarchy = avatar.AddChild("PBHierarchy");
            var pb1 = NewChain(hierarchy, "PB1", out var end1);
            var pb2 = NewChain(hierarchy, "PB2", out var end2);
            pb1.endpointPosition = pb2.endpointPosition = Vector3.up;
            var target = avatar.AddChild("MergeTarget");
            var merge = target.AddComponent<MergePhysBone>();
            merge.componentsSet.AddRange(new[] { pb1, pb2 });
            merge.endpointPositionConfig.@override = mode switch
            {
                "Copy" => MergePhysBone.EndPointPositionConfigStruct.Override.Copy,
                "Override" => MergePhysBone.EndPointPositionConfigStruct.Override.Override,
                _ => MergePhysBone.EndPointPositionConfigStruct.Override.Clear,
            };
            merge.endpointPositionConfig.value = Vector3.up * 2;
            target.AddComponent<ReplaceEndBoneWithEndpointPosition>();

            LogTestUtility.Test(scope =>
            {
                AvatarProcessor.ProcessAvatar(avatar);
                if (mode != "Clear")
                    scope.ExpectError(ErrorSeverity.Error, "ReplaceEndBoneWithEndpointPosition:validation:endpointPositionAlreadySet");
            });

            Assert.That(avatar.GetComponentsInChildren<VRCPhysBone>(true).Length, Is.EqualTo(1));
            var merged = target.GetComponent<VRCPhysBone>();
            Assert.That(merged.endpointPosition, Is.EqualTo(mode == "Override" ? Vector3.up * 2 : Vector3.up));
            if (mode == "Clear")
            {
                Assert.That(merged.ignoreTransforms.Count, Is.EqualTo(2));
                Assert.That(merged.ignoreTransforms.Any(t => t.parent == end1), Is.True);
                Assert.That(merged.ignoreTransforms.Any(t => t.parent == end2), Is.True);
            }
            else
            {
                Assert.That(merged.ignoreTransforms, Is.Empty);
            }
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

        [Test]
        public void AutoMergePreservesAllPhysBonesOnMarkedGameObject()
        {
            var avatar = TestUtils.NewAvatar();
            TestUtils.SetFxLayer(avatar, new AnimatorController());
            var hierarchy = avatar.AddChild("PBHierarchy");
            var owner = avatar.AddChild("Owner");
            var pb1 = NewChain(hierarchy, "PB1", out var end1, owner);
            var pb2 = NewChain(hierarchy, "PB2", out var end2, owner);
            var unrelated = NewChain(hierarchy, "Unrelated", out _);
            owner.AddComponent<ReplaceEndBoneWithEndpointPosition>();
            var trace = avatar.AddComponent<TraceAndOptimize>();
            trace.removeUnusedObjects = false;
            trace.debugOptions.skipReplaceEndBoneWithEndpointPosition = true;

            LogTestUtility.Test(_ => AvatarProcessor.ProcessAvatar(avatar));

            Assert.That(avatar.GetComponentsInChildren<VRCPhysBone>(true).Length, Is.EqualTo(3));
            Assert.That(owner.GetComponents<VRCPhysBone>(), Has.Member(pb1).And.Member(pb2));
            Assert.That(pb1.endpointPosition, Is.EqualTo(Vector3.up));
            Assert.That(pb2.endpointPosition, Is.EqualTo(Vector3.up));
            Assert.That(pb1.ignoreTransforms, Has.Member(end1));
            Assert.That(pb2.ignoreTransforms, Has.Member(end2));
            Assert.That(unrelated != null, Is.True);
            Assert.That(unrelated.endpointPosition, Is.EqualTo(Vector3.zero));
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

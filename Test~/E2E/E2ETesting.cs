using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;
#if AAO_VRCSDK3_AVATARS
using VRC.Dynamics;
using VRC.SDK3.Dynamics.PhysBone.Components;
#endif

namespace Anatawa12.AvatarOptimizer.Test.E2E
{
    // We should order test cases by issue / pr number.
    // If the test has issue, use issue number and add comment with link to the issue.
    // If the test does not have issue, use PR number that fixes the error and add comment with link to the PR.
    public class E2ETesting
    {
        #region Issue or Regression Testing

        [Test]
        public void PR1522_GCComponentDoesNotRemoveDisabledComponents()
        {
            // Create an avatar
            var avatar = TestUtils.NewAvatar();
            TestUtils.SetFxLayer(avatar, new AnimatorController());
            var rendererGO = new GameObject("Renderer");
            rendererGO.transform.SetParent(avatar.transform, false);
            var smr = rendererGO.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = TestUtils.NewCubeMesh();
            smr.enabled = false;
            avatar.AddComponent<TraceAndOptimize>();

            // Run NDMF
            AvatarProcessor.ProcessAvatar(avatar);

            // Run Checks
            Assert.That(smr == null, "SkinnedMeshRenderer should be removed by GCComponent");
            Assert.That(rendererGO == null, "SkinnedMeshRenderer should be removed by GCComponent");
        }

        [Test]
        public void Issue1559_KeyNotFoundWhenGeneratedObjectIsMovedByMergeBone()
        {
            // Create an avatar
            var avatar = TestUtils.NewAvatar();
            var bone = new GameObject("BoneToMerge");
            bone.transform.SetParent(avatar.transform, false);
            var parent = new GameObject("Parent"); // The bone will be merged by MergeBone
            parent.transform.SetParent(avatar.transform, false);
            var child = new GameObject("Child");
            child.transform.SetParent(parent.transform, false);
            var childSmr = child.AddComponent<SkinnedMeshRenderer>();
            childSmr.sharedMesh = TestUtils.NewCubeMeshWithBone();
            childSmr.bones = new Transform[] { bone.transform };
            childSmr.rootBone = bone.transform;
            childSmr.lightProbeUsage = LightProbeUsage.Off;
            childSmr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            childSmr.sharedMaterials = new[] { new Material(Shader.Find("Standard")) };
            var grandChild = new GameObject("GrandChild");
            grandChild.transform.SetParent(child.transform, false);
            var grandChildSmr = grandChild.AddComponent<SkinnedMeshRenderer>();
            grandChildSmr.sharedMesh = TestUtils.NewCubeMeshWithBone();
            grandChildSmr.bones = new Transform[] { bone.transform };
            grandChildSmr.rootBone = bone.transform;
            grandChildSmr.lightProbeUsage = LightProbeUsage.Off;
            grandChildSmr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            grandChildSmr.sharedMaterials = new[] { new Material(Shader.Find("Standard")) };
            // prevent 2nd sub-issue below
            var child2 = new GameObject("Child2");
            child2.transform.SetParent(parent.transform, false);
            child2.AddComponent<SkinnedMeshRenderer>().sharedMesh = TestUtils.NewCubeMesh();
            TestUtils.SetFxLayer(avatar, new AnimatorControllerBuilder("FX")
                .AddLayer("Base Layer", layer => layer
                    .NewClipState("AnimateChild", clip => clip
                        .AddPropertyBinding("Parent/Child", typeof(GameObject), "m_IsActive",
                            AnimationCurve.Linear(0, 0, 1, 1))))
                .AddLayer("1st Layer", 1, layer => layer
                    .NewClipState("AnimateChild", clip => clip
                        .AddPropertyBinding("Parent/Child2", typeof(GameObject), "m_IsActive",
                            AnimationCurve.Linear(0, 0, 1, 1))))
                .Build());
            avatar.AddComponent<TraceAndOptimize>();
            
            // Run NDMF.
            // The issue is exception is thrown here.
            AvatarProcessor.ProcessAvatar(avatar);

            // print hierarchy
            Debug.Log("Avatar Hierarchy After Process:");
            foreach (var tr in avatar.GetComponentsInChildren<Transform>(true))
                Debug.Log(string.Join("/", tr.ParentEnumerable(tr, includeMe: true).Reverse().Select(t => t.name)));
        }

        [Test]
        public void Issue1559_ParentIsRemovedWhenAutomaticallyMerged()
        {
            // Create an avatar
            var avatar = TestUtils.NewAvatar();
            var bone = new GameObject("BoneToMerge");
            bone.transform.SetParent(avatar.transform, false);
            var parent = new GameObject("Parent"); // The bone will be merged by MergeBone
            parent.transform.SetParent(avatar.transform, false);
            var child = new GameObject("Child");
            child.transform.SetParent(parent.transform, false);
            var childSmr = child.AddComponent<SkinnedMeshRenderer>();
            childSmr.sharedMesh = TestUtils.NewCubeMeshWithBone();
            childSmr.bones = new Transform[] { bone.transform };
            childSmr.rootBone = bone.transform;
            childSmr.lightProbeUsage = LightProbeUsage.Off;
            childSmr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            childSmr.sharedMaterials = new[] { new Material(Shader.Find("Standard")) };
            var grandChild = new GameObject("GrandChild");
            grandChild.transform.SetParent(child.transform, false);
            var grandChildSmr = grandChild.AddComponent<SkinnedMeshRenderer>();
            grandChildSmr.sharedMesh = TestUtils.NewCubeMeshWithBone();
            grandChildSmr.bones = new Transform[] { bone.transform };
            grandChildSmr.rootBone = bone.transform;
            grandChildSmr.lightProbeUsage = LightProbeUsage.Off;
            grandChildSmr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            grandChildSmr.sharedMaterials = new[] { new Material(Shader.Find("Standard")) };
            // prevent 2nd sub-issue below
            TestUtils.SetFxLayer(avatar, new AnimatorControllerBuilder("FX")
                .AddLayer("Base Layer", layer => layer
                    .NewClipState("AnimateChild", clip => clip
                        .AddPropertyBinding("Parent/Child", typeof(GameObject), "m_IsActive",
                            AnimationCurve.Linear(0, 0, 1, 1))))
                .Build());
            avatar.AddComponent<TraceAndOptimize>();
            
            // Run NDMF.
            // The issue is exception is thrown here.
            AvatarProcessor.ProcessAvatar(avatar);

            Assert.That(avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true),
                Has.Exactly(1).Not.Null);
        }


        [Test]
        public void Pr1631BasicWithIntermediate()
        {
            // create avatar with following tree
            // Root
            //  +- a
            //  |  `- b
            //  |     `- c
            //  |        `- Renderer0
            //  `- d
            //     `- e
            //        `- f
            //           `- Renderer1
            // and animations that toggles:
            // - a and d
            // - b and e
            // - c and f
            // in each different layers

            var avatar = TestUtils.NewAvatar();
            avatar.AddComponent<TraceAndOptimize>();
            var a = Utils.NewGameObject("a", avatar.transform);
            var b = Utils.NewGameObject("b", a.transform);
            var c = Utils.NewGameObject("c", b.transform);
            var d = Utils.NewGameObject("d", avatar.transform);
            var e = Utils.NewGameObject("e", d.transform);
            var f = Utils.NewGameObject("f", e.transform);
            var renderer0GameObject = Utils.NewGameObject("Renderer0", c.transform);
            var renderer1GameObject = Utils.NewGameObject("Renderer1", f.transform);
            var renderer0 = renderer0GameObject.AddComponent<SkinnedMeshRenderer>();
            var renderer1 = renderer1GameObject.AddComponent<SkinnedMeshRenderer>();
            var rootBone = Utils.NewGameObject("RootBone", avatar.transform);
            renderer0.rootBone = rootBone.transform;
            renderer1.rootBone = rootBone.transform;
            renderer0.probeAnchor = rootBone.transform;
            renderer1.probeAnchor = rootBone.transform;
            renderer0.sharedMesh = TestUtils.NewCubeMeshWithBone();
            renderer1.sharedMesh = TestUtils.NewCubeMeshWithBone();
            renderer0.bones = new[] { rootBone.transform };
            renderer1.bones = new[] { rootBone.transform };

            TestUtils.SetFxLayer(avatar, new AnimatorControllerBuilder("")
                .AddLayer("LayerA", sm =>
                {
                    sm.NewClipState("StateAD on", clip => clip
                        .AddPropertyBinding("a", typeof(GameObject), "m_IsActive",
                            new Keyframe(0, 0), new Keyframe(1, 1))
                        .AddPropertyBinding("d", typeof(GameObject), "m_IsActive",
                            new Keyframe(0, 0), new Keyframe(1, 1)));
                    sm.NewClipState("StateAD off", clip => clip
                        .AddPropertyBinding("a", typeof(GameObject), "m_IsActive",
                            new Keyframe(0, 1), new Keyframe(1, 0))
                        .AddPropertyBinding("d", typeof(GameObject), "m_IsActive",
                            new Keyframe(0, 1), new Keyframe(1, 0)));
                })
                .AddLayer("LayerB", 1, sm =>
                {
                    sm.NewClipState("StateBE on", clip => clip
                        .AddPropertyBinding("a/b", typeof(GameObject), "m_IsActive",
                            new Keyframe(0, 0), new Keyframe(1, 1))
                        .AddPropertyBinding("d/e", typeof(GameObject), "m_IsActive",
                            new Keyframe(0, 0), new Keyframe(1, 1)));
                })
                .AddLayer("LayerC", 1, sm =>
                {
                    sm.NewClipState("StateC", clip => clip
                        .AddPropertyBinding("a/b/c", typeof(GameObject), "m_IsActive",
                            new Keyframe(0, 0), new Keyframe(1, 1))
                        .AddPropertyBinding("d/e/f", typeof(GameObject), "m_IsActive",
                            new Keyframe(0, 0), new Keyframe(1, 1)));
                })
                .Build());

            // Run NDMF.
            // The issue is exception is thrown here.
            AvatarProcessor.ProcessAvatar(avatar);

            // assert that meshes are merged as expected, to verify test runs correctly
            // $$AAO_AUTO_MERGE_SMR_INTERMEDIATE_0 should be at root and $$AAO_AUTO_MERGE_SKINNED_MESH_1 in child
            var intermediate = avatar.transform.Find("$$AAO_AUTO_MERGE_SMR_INTERMEDIATE_0");
            Assert.That(intermediate, Is.Not.Null, $"Intermediate merged GameObject should exist\n{TestUtils.AvatarStructureString(avatar)}");
            var mergedMesh = intermediate.Find("$$AAO_AUTO_MERGE_SKINNED_MESH_1");
            Assert.That(mergedMesh, Is.Not.Null, $"Merged SkinnedMeshRenderer should exist\n{TestUtils.AvatarStructureString(avatar)}");
            Assert.That(mergedMesh.GetComponent<SkinnedMeshRenderer>(), Is.Not.Null, $"Merged SkinnedMeshRenderer component should exist\n{TestUtils.AvatarStructureString(avatar)}");
            Assert.That(a == null, $"GameObject 'a' should be removed\n{TestUtils.AvatarStructureString(avatar)}");
            Assert.That(b == null, $"GameObject 'b' should be removed\n{TestUtils.AvatarStructureString(avatar)}");
            Assert.That(c == null, $"GameObject 'c' should be removed\n{TestUtils.AvatarStructureString(avatar)}");
            Assert.That(d == null, $"GameObject 'd' should be removed\n{TestUtils.AvatarStructureString(avatar)}");
            Assert.That(e == null, $"GameObject 'e' should be removed\n{TestUtils.AvatarStructureString(avatar)}");
            Assert.That(f == null, $"GameObject 'f' should be removed\n{TestUtils.AvatarStructureString(avatar)}");
            Assert.That(renderer0GameObject == null, $"GameObject 'renderer0' should be removed\n{TestUtils.AvatarStructureString(avatar)}");
            Assert.That(renderer1GameObject == null, $"GameObject 'renderer1' should be removed\n{TestUtils.AvatarStructureString(avatar)}");
        }

        [Test]
        public void Issue1630MergeSmrMergeSameNameBlendShape()
        {
            // mesh A and B has blendShape named "BlendShape" and merged to single mesh with manually configured MergeSMR
            // Animation targeting A.BlendShape and B.BlendShape should be remapped correctly without error
            var avatar = TestUtils.NewAvatar();
            var meshA = TestUtils.NewCubeMesh();
            meshA.AddBlendShapeFrame("BlendShape", 100f, TestUtils.NewCubeBlendShapeFrame((0, Vector3.up)), null, null);
            var meshB = TestUtils.NewCubeMesh();
            meshB.AddBlendShapeFrame("BlendShape", 100f, TestUtils.NewCubeBlendShapeFrame((0, Vector3.up)), null, null);
            var goA = Utils.NewGameObject("MeshA", avatar.transform);
            var goB = Utils.NewGameObject("MeshB", avatar.transform);
            var smrA = goA.AddComponent<SkinnedMeshRenderer>();
            var smrB = goB.AddComponent<SkinnedMeshRenderer>();
            smrA.sharedMesh = meshA;
            smrB.sharedMesh = meshB;
            var mergeSMRGO = Utils.NewGameObject("MergeSMR", avatar.transform);
            var mergeSMRRenderer = mergeSMRGO.AddComponent<SkinnedMeshRenderer>();
            var mergeSMR = mergeSMRGO.AddComponent<MergeSkinnedMesh>();
            mergeSMR.blendShapeMode = MergeSkinnedMesh.BlendShapeMode.MergeSameName;
            mergeSMR.renderersSet.SetValueNonPrefab(new[] { smrA, smrB });
            mergeSMRRenderer.probeAnchor = mergeSMR.transform;
            mergeSMRRenderer.rootBone = mergeSMR.transform;

            TestUtils.SetFxLayer(avatar, new AnimatorControllerBuilder("")
                .AddLayer("Base Layer", sm =>
                {
                    sm.NewClipState("AnimateBlendShapes", clip => clip
                        .AddPropertyBinding("MeshA", typeof(SkinnedMeshRenderer), "blendShape.BlendShape",
                            new Keyframe(0, 0), new Keyframe(1, 100))
                        .AddPropertyBinding("MeshB", typeof(SkinnedMeshRenderer), "blendShape.BlendShape",
                            new Keyframe(0, 0), new Keyframe(1, 100)));
                })
                .Build());

            LogTestUtility.Test(_ =>
            {
                AvatarProcessor.ProcessAvatar(avatar);
            });

            // if no error is reported, test is passed
        }

#if AAO_VRCSDK3_AVATARS
        [Test]
        public void Issue1645_AutoMergePhysBone_Enables_Disabled_PhysBone()
        {
            var avatar = TestUtils.NewAvatar();
            var pb1 = Utils.NewGameObject("PB1", avatar.transform);
            var pbTarget1 = Utils.NewGameObject("PBTarget", pb1.transform);
            var pbComponent1 = pb1.AddComponent<VRCPhysBone>();
            pbComponent1.endpointPosition = Vector3.up;
            pbComponent1.enabled = false;
            pbComponent1.allowGrabbing = VRCPhysBoneBase.AdvancedBool.False;
            pbTarget1.AddComponent<MeshRenderer>();
            pbTarget1.AddComponent<MeshFilter>().sharedMesh = TestUtils.NewCubeMesh();
            var pb2 = Utils.NewGameObject("PB2", avatar.transform);
            var pbTarget2 = Utils.NewGameObject("PBTarget2", pb2.transform);
            var pbComponent2 = pb2.AddComponent<VRCPhysBone>();
            pbComponent2.endpointPosition = Vector3.up;
            pbComponent2.enabled = false;
            pbComponent2.allowGrabbing = VRCPhysBoneBase.AdvancedBool.False;
            pbTarget2.AddComponent<MeshRenderer>();
            pbTarget2.AddComponent<MeshFilter>().sharedMesh = TestUtils.NewCubeMesh();
            TestUtils.SetFxLayer(avatar, new AnimatorControllerBuilder("").Build());
            avatar.AddComponent<TraceAndOptimize>();

            LogTestUtility.Test(_ =>
            {
                AvatarProcessor.ProcessAvatar(avatar);
            });

            Assert.That(avatar.GetComponentsInChildren<VRCPhysBone>(), Is.Empty, "No PhysBone should remain after processing");
        }
#endif

        [Test]
        public void Issue1648_MergeMaterialSlots_Doesnt_Map_Slot_Animations()
        {
            var avatar = TestUtils.NewAvatar();
            avatar.AddComponent<TraceAndOptimize>();
            var mesh = TestUtils.NewCubeMesh(subMeshCount: 3);
            var go = Utils.NewGameObject("Mesh", avatar.transform);
            var smr = go.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;
            var material1 = new Material(Shader.Find("Standard"));
            material1.name = "Material1";
            var material2 = new Material(Shader.Find("Standard"));
            material2.name = "Material2";
            var material3 = new Material(Shader.Find("Standard"));
            material3.name = "Material3";
            smr.sharedMaterials = new[] { material1, material1, material2 };

            TestUtils.SetFxLayer(avatar, new AnimatorControllerBuilder("")
                .AddLayer("Base Layer", sm =>
                {
                    sm.NewClipState("AnimateMaterialSlots", clip => clip
                        .AddObjectReferenceBinding("Mesh", typeof(SkinnedMeshRenderer), "m_Materials.Array.data[2]",
                            new ObjectReferenceKeyframe { time = 0, value = material2 },
                            new ObjectReferenceKeyframe { time = 1, value = material3 }));
                })
                .Build());

            LogTestUtility.Test(_ =>
            {
                AvatarProcessor.ProcessAvatar(avatar);
            });

            // assert merged state

            Assert.That(smr.sharedMaterials, Has.Length.EqualTo(2), "Material slots should be merged to 2");
            Assert.That(smr.sharedMaterials[0].name, Does.Contain(material1.name), "Material1 should be used as the merged material for slot 0 and 1");
            Assert.That(smr.sharedMaterials[1].name, Does.Contain(material2.name), "Material1 should be used as the merged material for slot 2");

            var parsed =
                new AnimatorParsersV2.AnimatorParser(mmdWorldCompatibility: true).GatherAnimationModifications(
                    new BuildContext(avatar, null));

            Assert.That(parsed.ObjectNodes.Keys, Has.Exactly(1).Matches<(ComponentOrGameObject target, string prop)>(x => 
                x.target.Value == smr && x.prop == "m_Materials.Array.data[1]"), "Material slot animation should be remapped to the correct slot");
        }

        [Test]
        public void Issue1648_MergeMaterialSlots_Incorrectly_Merge_Animated_Slots_NoShuffle()
        {
            var avatar = TestUtils.NewAvatar();
            var traceAndOptimize = avatar.AddComponent<TraceAndOptimize>();
            traceAndOptimize.allowShuffleMaterialSlots = false;
            var mesh = TestUtils.NewCubeMesh(subMeshCount: 3);
            var go = Utils.NewGameObject("Mesh", avatar.transform);
            var smr = go.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;
            var material1 = new Material(Shader.Find("Standard"));
            material1.name = "Material1";
            var material2 = new Material(Shader.Find("Standard"));
            material2.name = "Material2";
            var material3 = new Material(Shader.Find("Standard"));
            material3.name = "Material3";
            smr.sharedMaterials = new[] { material1, material1, material2 };

            TestUtils.SetFxLayer(avatar, new AnimatorControllerBuilder("")
                .AddLayer("Base Layer", sm =>
                {
                    sm.NewClipState("AnimateMaterialSlots", clip => clip
                        .AddObjectReferenceBinding("Mesh", typeof(SkinnedMeshRenderer), "m_Materials.Array.data[1]",
                            new ObjectReferenceKeyframe { time = 0, value = material2 },
                            new ObjectReferenceKeyframe { time = 1, value = material3 }));
                })
                .Build());

            LogTestUtility.Test(_ =>
            {
                AvatarProcessor.ProcessAvatar(avatar);
            });

            // assert merged state

            Assert.That(smr.sharedMaterials, Has.Length.EqualTo(3), "Material slots should NOT be merged.");
        }

        [Test]
        public void Issue1648_MergeMaterialSlots_Incorrectly_Merge_Animated_Slots_Shuffle()
        {
            var avatar = TestUtils.NewAvatar();
            var traceAndOptimize = avatar.AddComponent<TraceAndOptimize>();
            traceAndOptimize.allowShuffleMaterialSlots = true;
            var mesh = TestUtils.NewCubeMesh(subMeshCount: 3);
            var go = Utils.NewGameObject("Mesh", avatar.transform);
            var smr = go.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;
            var material1 = new Material(Shader.Find("Standard"));
            material1.name = "Material1";
            var material2 = new Material(Shader.Find("Standard"));
            material2.name = "Material2";
            var material3 = new Material(Shader.Find("Standard"));
            material3.name = "Material3";
            smr.sharedMaterials = new[] { material1, material1, material2 };

            TestUtils.SetFxLayer(avatar, new AnimatorControllerBuilder("")
                .AddLayer("Base Layer", sm =>
                {
                    sm.NewClipState("AnimateMaterialSlots", clip => clip
                        .AddObjectReferenceBinding("Mesh", typeof(SkinnedMeshRenderer), "m_Materials.Array.data[1]",
                            new ObjectReferenceKeyframe { time = 0, value = material2 },
                            new ObjectReferenceKeyframe { time = 1, value = material3 }));
                })
                .Build());

            LogTestUtility.Test(_ =>
            {
                AvatarProcessor.ProcessAvatar(avatar);
            });

            // assert merged state

            Assert.That(smr.sharedMaterials, Has.Length.EqualTo(3), "Material slots should NOT be merged.");
        }

#if AAO_VRCSDK3_AVATARS
        [Test]
        public void Issue1655_AutoMergePB_Should_Not_Merge_PhysBones_Targeting_Same_Target()
        {
            var avatar = TestUtils.NewAvatar();
            var pbTarget = Utils.NewGameObject("PBTarget", avatar.transform);
            var pb1 = Utils.NewGameObject("PB1", avatar.transform);
            var pbComponent1 = pb1.AddComponent<VRCPhysBone>();
            pbComponent1.endpointPosition = Vector3.up;
            pbComponent1.rootTransform = pbTarget.transform;
            pbComponent1.allowGrabbing = VRCPhysBoneBase.AdvancedBool.False;
            var pb2 = Utils.NewGameObject("PB2", avatar.transform);
            var pbComponent2 = pb2.AddComponent<VRCPhysBone>();
            pbComponent2.endpointPosition = Vector3.up;
            pbComponent2.rootTransform = pbTarget.transform;
            pbComponent2.allowGrabbing = VRCPhysBoneBase.AdvancedBool.False;
            TestUtils.SetFxLayer(avatar, new AnimatorControllerBuilder("").Build());
            // we nned to keep pbTarget
            var meshFilter = pbTarget.AddComponent<MeshFilter>();
            meshFilter.sharedMesh = TestUtils.NewCubeMesh();
            pbTarget.AddComponent<MeshRenderer>();

            avatar.AddComponent<TraceAndOptimize>();

            LogTestUtility.Test(_ =>
            {
                AvatarProcessor.ProcessAvatar(avatar);
            });

            Assert.That(avatar.GetComponentsInChildren<VRCPhysBone>(), Has.Length.EqualTo(2), "PhysBones should NOT be merged.");
            Assert.That(pb1 != null, "PB1 should not be merged");
            Assert.That(pb2 != null, "PB2 should not be merged");
        }

        [Test]
        public void PR1675_AutoMergePB_Targeting_External_Bone()
        {
            var outOfAvatar = new GameObject("OutOfAvatarRoot");
            var outAvatarPbTarget1 = Utils.NewGameObject("OutAvatarPBTarget1", outOfAvatar.transform);
            var outAvatarPbTarget2 = Utils.NewGameObject("OutAvatarPBTarget2", outOfAvatar.transform);
            var outAvatarPbTarget3 = Utils.NewGameObject("OutAvatarPBTarget3", outOfAvatar.transform);

            var avatar = TestUtils.NewAvatar();
            var pb1 = Utils.NewGameObject("PB1", avatar.transform);
            var pbComponent1 = pb1.AddComponent<VRCPhysBone>();
            pbComponent1.rootTransform = outAvatarPbTarget1.transform;
            pbComponent1.endpointPosition = Vector3.up;
            pbComponent1.allowGrabbing = VRCPhysBoneBase.AdvancedBool.False;
            var pb2 = Utils.NewGameObject("PB2", avatar.transform);
            var pbComponent2 = pb2.AddComponent<VRCPhysBone>();
            pbComponent2.endpointPosition = Vector3.up;
            pbComponent2.rootTransform = outAvatarPbTarget2.transform;
            pbComponent2.allowGrabbing = VRCPhysBoneBase.AdvancedBool.False;
            TestUtils.SetFxLayer(avatar, new AnimatorControllerBuilder("").Build());
            avatar.AddComponent<TraceAndOptimize>();

            LogTestUtility.Test(_ =>
            {
                AvatarProcessor.ProcessAvatar(avatar);
            });
        }
        
#if !AAO_VRCSDK3_AVATARS_3_8_0 // There is a bug in VRCSDK 3.8.0
        [Test]
        public void PR1675_ManualMergePB_Targeting_External_Bone()
        {
            var outOfAvatar = new GameObject("OutOfAvatarRoot");
            var outAvatarPbTarget1 = Utils.NewGameObject("OutAvatarPBTarget1", outOfAvatar.transform);
            var outAvatarPbTarget2 = Utils.NewGameObject("OutAvatarPBTarget2", outOfAvatar.transform);
            var outAvatarPbTarget3 = Utils.NewGameObject("OutAvatarPBTarget3", outOfAvatar.transform);

            var avatar = TestUtils.NewAvatar();
            var pb1 = Utils.NewGameObject("PB1", avatar.transform);
            var pbComponent1 = pb1.AddComponent<VRCPhysBone>();
            pbComponent1.rootTransform = outAvatarPbTarget1.transform;
            pbComponent1.endpointPosition = Vector3.up;
            pbComponent1.allowGrabbing = VRCPhysBoneBase.AdvancedBool.False;
            var pb2 = Utils.NewGameObject("PB2", avatar.transform);
            var pbComponent2 = pb2.AddComponent<VRCPhysBone>();
            pbComponent2.endpointPosition = Vector3.up;
            pbComponent2.rootTransform = outAvatarPbTarget2.transform;
            pbComponent2.allowGrabbing = VRCPhysBoneBase.AdvancedBool.False;

            var mergePB = Utils.NewGameObject("MergePB", avatar.transform);
            var mergePBComponent = mergePB.AddComponent<MergePhysBone>();
            mergePBComponent.componentsSet.AddRange(new[] { pbComponent1, pbComponent2 });

            TestUtils.SetFxLayer(avatar, new AnimatorControllerBuilder("").Build());
            avatar.AddComponent<TraceAndOptimize>();

            LogTestUtility.Test(c =>
            {
                AvatarProcessor.ProcessAvatar(avatar);
                c.ExpectError(ErrorSeverity.Error, "MergePhysBone:error:physbone-outside-of-avatar-root");
            });
        }
#endif

        // similar to 1645 but disabled with IsActive of parent GameObject, which is more common case and was not fixed by 1645 fix.
        [Test]
        public void Issue1682_AutoMergePB_Activates_PB_Disabled_With_GameObject_IsActivate()
        {
            
            var avatar = TestUtils.NewAvatar();
            var pb1 = Utils.NewGameObject("PB1", avatar.transform);
            var pbTarget1 = Utils.NewGameObject("PBTarget", pb1.transform);
            var pbComponent1 = pb1.AddComponent<VRCPhysBone>();
            pbComponent1.endpointPosition = Vector3.up;
            pbComponent1.allowGrabbing = VRCPhysBoneBase.AdvancedBool.False;
            pb1.SetActive(false);
            pbTarget1.AddComponent<MeshRenderer>();
            pbTarget1.AddComponent<MeshFilter>().sharedMesh = TestUtils.NewCubeMesh();
            var pb2 = Utils.NewGameObject("PB2", avatar.transform);
            var pbTarget2 = Utils.NewGameObject("PBTarget2", pb2.transform);
            var pbComponent2 = pb2.AddComponent<VRCPhysBone>();
            pbComponent2.endpointPosition = Vector3.up;
            pbComponent2.allowGrabbing = VRCPhysBoneBase.AdvancedBool.False;
            pb2.SetActive(false);
            pbTarget2.AddComponent<MeshRenderer>();
            pbTarget2.AddComponent<MeshFilter>().sharedMesh = TestUtils.NewCubeMesh();
            TestUtils.SetFxLayer(avatar, new AnimatorControllerBuilder("").Build());
            avatar.AddComponent<TraceAndOptimize>();

            LogTestUtility.Test(_ =>
            {
                AvatarProcessor.ProcessAvatar(avatar);
            });

            Assert.That(avatar.GetComponentsInChildren<VRCPhysBone>(), Is.Empty, "No PhysBone should remain after processing");
        }
#endif

        // https://github.com/anatawa12/AvatarOptimizer/issues/1708
        [Test]
        public void Issue1708_MakeChildrenEarlyDoesNotThrowGCComponentInfoContextNotActive()
        {
            // Create an avatar with a MakeChildren component configured to run early (executeEarly = true).
            // Before the fix this threw "Extension GCComponentInfoContext not active" because the early
            // pass runs in the Resolving phase before GCComponentInfoContext is initialized.
            var avatar = TestUtils.NewAvatar();
            var parent = Utils.NewGameObject("Parent", avatar.transform);
            var child = Utils.NewGameObject("Child", avatar.transform);

            var makeChildren = parent.AddComponent<MakeChildren>();
            makeChildren.executeEarly = true;
            makeChildren.children.AddRange(new[] { child.transform });

            TestUtils.SetFxLayer(avatar, new AnimatorController());

            // Should complete without throwing an exception
            AvatarProcessor.ProcessAvatar(avatar);

            // The child should have been reparented to the parent
            Assert.That(child.transform.parent, Is.EqualTo(parent.transform));
        }

#if AAO_VRCSDK3_AVATARS_IGNORE_OTHER_PHYSBONE
        // The problematic case: We broke ignore other PhysBones
        // https://github.com/anatawa12/AvatarOptimizer/issues/1713
        [Test]
        public void Issue1713_RemovingDisabledPhysBoneBreaksIgnoreOtherPhysBone()
        {
            var avatar = TestUtils.NewAvatar();
            TestUtils.SetFxLayer(avatar, new AnimatorController());
            avatar.AddComponent<TraceAndOptimize>();

            var parentPhysBoneRoot = Utils.NewGameObject("ParentPhysBoneRoot", avatar.transform);
            var pbChain1 = Utils.NewGameObject("PBChain1", parentPhysBoneRoot.transform);
            var pbChain2 = Utils.NewGameObject("PBChain2", pbChain1.transform);
            var pbChain3 = Utils.NewGameObject("PBChain3", pbChain2.transform);
            var parentPhysBone = parentPhysBoneRoot.AddComponent<VRCPhysBone>();
            parentPhysBone.ignoreOtherPhysBones = true;
            parentPhysBone.maxStretch = 1; // Prevent ReplaceEndBone with Endpoint Position
            var childPhysBone = pbChain2.AddComponent<VRCPhysBone>();
            childPhysBone.enabled = false; // To be removed
            // To make those component entrypoint
            pbChain3.AddComponent<SkinnedMeshRenderer>().sharedMesh = TestUtils.NewCubeMesh();

            parentPhysBone.InitTransforms(force: true);
            var beforeBones = parentPhysBone.bones.ToList();

            Assert.That(beforeBones.Count, Is.EqualTo(2));

            AvatarProcessor.ProcessAvatar(avatar);

            parentPhysBone.InitTransforms(force: true);
            var afterBones = parentPhysBone.bones.ToList();
            Assert.That(afterBones, Is.EqualTo(beforeBones));
        }

        // Same but with externally configured physbones
        // https://github.com/anatawa12/AvatarOptimizer/issues/1713
        [Test]
        public void Issue1713_RemovingDisabledPhysBoneBreaksIgnoreOtherPhysBone_ExternallyConfigured()
        {
            var avatar = TestUtils.NewAvatar();
            TestUtils.SetFxLayer(avatar, new AnimatorController());
            avatar.AddComponent<TraceAndOptimize>();

            var parentPhysBoneRoot = Utils.NewGameObject("ParentPhysBoneRoot", avatar.transform);
            var pbChain1 = Utils.NewGameObject("PBChain1", parentPhysBoneRoot.transform);
            var pbChain2 = Utils.NewGameObject("PBChain2", pbChain1.transform);
            var pbChain3 = Utils.NewGameObject("PBChain3", pbChain2.transform);
            var parentPhysBone = parentPhysBoneRoot.AddComponent<VRCPhysBone>();
            parentPhysBone.ignoreOtherPhysBones = true;
            parentPhysBone.maxStretch = 1; // Prevent ReplaceEndBone with Endpoint Position
            var pbPlace = Utils.NewGameObject("PBPlace", avatar.transform);
            var childPhysBone = pbPlace.AddComponent<VRCPhysBone>();
            childPhysBone.enabled = false; // To be removed
            childPhysBone.rootTransform = pbChain2.transform;
            // To make those component entrypoint
            pbChain3.AddComponent<SkinnedMeshRenderer>().sharedMesh = TestUtils.NewCubeMesh();

            parentPhysBone.InitTransforms(force: true);
            var beforeBones = parentPhysBone.bones.ToList();

            // Externally configured VRCPhysBones are not considered in ignoreOtherPhysBones
            Assert.That(beforeBones.Count, Is.EqualTo(2));

            AvatarProcessor.ProcessAvatar(avatar);

            parentPhysBone.InitTransforms(force: true);
            var afterBones = parentPhysBone.bones.ToList();
            Assert.That(afterBones, Is.EqualTo(beforeBones));
        }
#endif

#if AAO_VRCSDK3_AVATARS
        // https://github.com/anatawa12/AvatarOptimizer/issues/1722
        // MergePhysBoneCollider was checking IsActive animation only on the target bone's hierarchy,
        // so colliders targeting the same external bone but with different toggle states on their own
        // parent GameObjects were incorrectly merged.
        [Test]
        public void Issue1722_MergePhysBoneCollider_ShouldNotMerge_DifferentlyToggled_CollidersTargetingExternalBone()
        {
            var avatar = TestUtils.NewAvatar();

            // Target bone inside the avatar at root level — no toggle animation on it.
            // This is the "external" bone both colliders point to (external to their own sub-trees).
            var targetBone = Utils.NewGameObject("TargetBone", avatar.transform);
            var targetBoneChild = Utils.NewGameObject("TargetBoneChild", targetBone.transform);
            var targetBoneGrandChild = Utils.NewGameObject("TargetBoneGrandChild", targetBoneChild.transform);

            // Parent GameObjects for the two colliders, each toggled by a separate animation layer.
            var colliderParent1 = Utils.NewGameObject("ColliderParent1", avatar.transform);
            var colliderParent2 = Utils.NewGameObject("ColliderParent2", avatar.transform);

            // Both colliders target the same external bone with identical shape parameters.
            var collider1 = colliderParent1.AddComponent<VRCPhysBoneCollider>();
            collider1.rootTransform = targetBone.transform;
            collider1.shapeType = VRCPhysBoneColliderBase.ShapeType.Sphere;
            collider1.radius = 0.1f;

            var collider2 = colliderParent2.AddComponent<VRCPhysBoneCollider>();
            collider2.rootTransform = targetBone.transform;
            collider2.shapeType = VRCPhysBoneColliderBase.ShapeType.Sphere;
            collider2.radius = 0.1f;

            // PhysBone on the target bone, referencing both colliders, with a rendered mesh to
            // keep the bone chain (and thus the PhysBone and its colliders) alive after GC.
            var physBone = targetBone.AddComponent<VRCPhysBone>();
            physBone.colliders.Add(collider1);
            physBone.colliders.Add(collider2);
            var smr = targetBoneGrandChild.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = TestUtils.NewCubeMesh();

            // Layer1 toggles ColliderParent1, Layer2 independently toggles ColliderParent2.
            TestUtils.SetFxLayer(avatar, new AnimatorControllerBuilder("")
                .AddLayer("Layer1", sm =>
                {
                    sm.NewClipState("State1", clip => clip
                        .AddPropertyBinding("ColliderParent1", typeof(GameObject), "m_IsActive",
                            new Keyframe(0, 0), new Keyframe(1, 1)));
                })
                .AddLayer("Layer2", sm =>
                {
                    sm.NewClipState("State2", clip => clip
                        .AddPropertyBinding("ColliderParent2", typeof(GameObject), "m_IsActive",
                            new Keyframe(0, 0), new Keyframe(1, 1)));
                })
                .Build());
            avatar.AddComponent<TraceAndOptimize>();

            AvatarProcessor.ProcessAvatar(avatar);

            // Both colliders must still exist because they can be independently toggled.
            Assert.That(avatar.GetComponentsInChildren<VRCPhysBoneCollider>(true), Has.Length.EqualTo(2),
                "Colliders with different toggle animations targeting the same external bone should NOT be merged");
        }

        // Regression test: when the root transform is listed in ignoreTransforms, the PhysBone should not be removed.
        [Test]
        public void Issue1720_IgnoreTransform_Root_Removed_Incorrectly()
        {
            var avatar = TestUtils.NewAvatar();
            TestUtils.SetFxLayer(avatar, new AnimatorController());
            avatar.AddComponent<TraceAndOptimize>();

            var physBoneRoot = Utils.NewGameObject("PhysBoneRoot", avatar.transform);
            var pbChain11 = Utils.NewGameObject("PBChain11", physBoneRoot.transform);
            var pbChain12 = Utils.NewGameObject("PBChain12", pbChain11.transform);
            var pbChain13 = Utils.NewGameObject("PBChain13", pbChain12.transform);
            var pbChain21 = Utils.NewGameObject("PBChain21", physBoneRoot.transform);
            var pbChain22 = Utils.NewGameObject("PBChain22", pbChain21.transform);
            var pbChain23 = Utils.NewGameObject("PBChain23", pbChain22.transform);
            var cube1 = Utils.NewGameObject("Cube", avatar.transform).AddComponent<SkinnedMeshRenderer>();
            cube1.sharedMesh = TestUtils.NewCubeMesh();
            cube1.rootBone = pbChain13.transform;
            var cube2 = Utils.NewGameObject("Cube", avatar.transform).AddComponent<SkinnedMeshRenderer>();
            cube2.sharedMesh = TestUtils.NewCubeMesh();
            cube2.rootBone = pbChain23.transform;
            var pb = physBoneRoot.AddComponent<VRCPhysBone>();
            pb.ignoreTransforms.Add(physBoneRoot.transform);

            AvatarProcessor.ProcessAvatar(avatar);

            Assert.That(pb != null, "PhysBone with its root transform in Ignore Transforms should not be removed");
        }

        // AAO previously breaks the avatar behavior if:
        // - the parent of PhysBone has mergeable PhysBone children only
        //   - in other words, the PhysBones are merged to parent transform in previous conditions
        // - the parent of PhysBone is animated in some way
        //   - this includes other components like Constraints. original case uses constraint so this test will also use constraints.
        [Test]
        public void Issue1725_MergePhysBone_And_Animated_Parent()
        {
            var avatar = TestUtils.NewAvatar();
            TestUtils.SetFxLayer(avatar, new AnimatorController());
            avatar.AddComponent<TraceAndOptimize>();

            var pbParent = Utils.NewGameObject("PBParent", avatar.transform);
            var pbChain11 = Utils.NewGameObject("PBChain11", pbParent.transform);
            var pbChain12 = Utils.NewGameObject("PBChain12", pbChain11.transform);
            var pbChain13 = Utils.NewGameObject("PBChain13", pbChain12.transform);
            var pbChain21 = Utils.NewGameObject("PBChain21", pbParent.transform);
            var pbChain22 = Utils.NewGameObject("PBChain22", pbChain21.transform);
            var pbChain23 = Utils.NewGameObject("PBChain23", pbChain22.transform);
            var pb1 = pbChain11.AddComponent<VRCPhysBone>();
            var pb2 = pbChain21.AddComponent<VRCPhysBone>();
            pb1.allowGrabbing = pb2.allowGrabbing = VRCPhysBoneBase.AdvancedBool.False;
            pb1.allowCollision = pb2.allowCollision = VRCPhysBoneBase.AdvancedBool.False;
            pb1.allowPosing = pb2.allowPosing = VRCPhysBoneBase.AdvancedBool.False;
            var cube1 = Utils.NewGameObject("Cube", avatar.transform).AddComponent<SkinnedMeshRenderer>();
            cube1.sharedMesh = TestUtils.NewCubeMesh();
            cube1.rootBone = pbChain13.transform;
            var cube2 = Utils.NewGameObject("Cube", avatar.transform).AddComponent<SkinnedMeshRenderer>();
            cube2.sharedMesh = TestUtils.NewCubeMesh();
            cube2.rootBone = pbChain23.transform;

            var pbParentConstraint = pbParent.AddComponent<PositionConstraint>();
            pbParentConstraint.AddSource(new ConstraintSource()
            {
                weight = 1,
                sourceTransform = pbParent.transform
            });
            pbParentConstraint.weight = 0.4f;
            pbParentConstraint.GetType().GetMethod("ActivateAndPreserveOffset",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!
                .Invoke(pbParentConstraint, Array.Empty<Object>());

            AvatarProcessor.ProcessAvatar(avatar);

            Assert.That(pb1 == null);
            Assert.That(pb2 == null);
            Assert.That(pbChain11.transform.parent, Is.Not.EqualTo(pbParent.transform), "PB Chain 1 parent should be changed");
            Assert.That(pbChain21.transform.parent, Is.Not.EqualTo(pbParent.transform), "PB Chain 2 parent should be changed");
            var pb = avatar.GetComponentsInChildren<VRCPhysBone>();
            Assert.That(pb, Has.Length.EqualTo(1));
            Assert.That(pb[0].GetTarget(), Is.Not.EqualTo(pbParent.transform));
            Assert.That(pb[0].GetTarget().parent, Is.EqualTo(pbParent.transform));
            Assert.That(pb[0].GetTarget(), Is.EqualTo(pbChain11.transform.parent), "PB Chain 1 parent should be pb target");
            Assert.That(pb[0].GetTarget(), Is.EqualTo(pbChain21.transform.parent), "PB Chain 2 parent should be pb target");
        }

        // This negative to issue 1725; we should merge to parent transform if nothing prevents them
        [Test]
        public void Issue1725_MergePhysBone_MergeToParent()
        {
            var avatar = TestUtils.NewAvatar();
            TestUtils.SetFxLayer(avatar, new AnimatorController());
            avatar.AddComponent<TraceAndOptimize>();

            var pbParent = Utils.NewGameObject("PBParent", avatar.transform);
            var pbChain11 = Utils.NewGameObject("PBChain11", pbParent.transform);
            var pbChain12 = Utils.NewGameObject("PBChain12", pbChain11.transform);
            var pbChain13 = Utils.NewGameObject("PBChain13", pbChain12.transform);
            var pbChain21 = Utils.NewGameObject("PBChain21", pbParent.transform);
            var pbChain22 = Utils.NewGameObject("PBChain22", pbChain21.transform);
            var pbChain23 = Utils.NewGameObject("PBChain23", pbChain22.transform);
            var pb1 = pbChain11.AddComponent<VRCPhysBone>();
            var pb2 = pbChain21.AddComponent<VRCPhysBone>();
            pb1.allowGrabbing = pb2.allowGrabbing = VRCPhysBoneBase.AdvancedBool.False;
            pb1.allowCollision = pb2.allowCollision = VRCPhysBoneBase.AdvancedBool.False;
            pb1.allowPosing = pb2.allowPosing = VRCPhysBoneBase.AdvancedBool.False;
            var cube1 = Utils.NewGameObject("Cube", avatar.transform).AddComponent<SkinnedMeshRenderer>();
            cube1.sharedMesh = TestUtils.NewCubeMesh();
            cube1.rootBone = pbChain13.transform;
            var cube2 = Utils.NewGameObject("Cube", avatar.transform).AddComponent<SkinnedMeshRenderer>();
            cube2.sharedMesh = TestUtils.NewCubeMesh();
            cube2.rootBone = pbChain23.transform;

            AvatarProcessor.ProcessAvatar(avatar);

            Assert.That(pb1 == null);
            Assert.That(pb2 == null);
            Assert.That(pbChain11.transform.parent, Is.EqualTo(pbParent.transform), "PB Chain 1 parent should be changed");
            Assert.That(pbChain21.transform.parent, Is.EqualTo(pbParent.transform), "PB Chain 2 parent should be changed");
            var pb = avatar.GetComponentsInChildren<VRCPhysBone>();
            Assert.That(pb, Has.Length.EqualTo(1));
            Assert.That(pb[0].GetTarget(), Is.EqualTo(pbParent.transform));
            Assert.That(pb[0].GetTarget(), Is.EqualTo(pbChain11.transform.parent), "PB Chain 1 parent should be pb target");
            Assert.That(pb[0].GetTarget(), Is.EqualTo(pbChain21.transform.parent), "PB Chain 2 parent should be pb target");
        }

#endif

        [Test]
        public void Issue1741_AutoMergeSkinnedMesh_SingleAnimator_NoToggle()
        {
            // SMR0 is not animated, SMR1 is animated by root animator,
            // SMR2 is animated by other animator thus moved under the animator
            var avatar = TestUtils.NewAvatar();
            avatar.AddComponent<TraceAndOptimize>();
            var armature = Utils.NewGameObject("Armature", avatar.transform);
            var root = Utils.NewGameObject("Root", armature.transform);
            var bone0 = Utils.NewGameObject("Bone0", root.transform);
            var bone1 = Utils.NewGameObject("Bone1", root.transform);
            var bone2 = Utils.NewGameObject("Bone2", root.transform);
            var smr0Object = Utils.NewGameObject("SMR0", avatar.transform);
            var smr0 = smr0Object.AddComponent<SkinnedMeshRenderer>();
            var smr0Mesh = TestUtils.NewCubeMeshWithBone();
            smr0Mesh.AddBlendShapeFrame("test", 100, TestUtils.NewCubeBlendShapeFrame((0, Vector3.up)), null, null);
            smr0.sharedMesh = smr0Mesh;
            smr0.bones = new[] { bone0.transform };
            smr0.rootBone = root.transform;
            smr0.probeAnchor = root.transform;
            smr0.localBounds = new Bounds(Vector3.zero, Vector3.one);
            var smr1Object = Utils.NewGameObject("SMR1", avatar.transform);
            var smr1 = smr1Object.AddComponent<SkinnedMeshRenderer>();
            var smr1Mesh = TestUtils.NewCubeMeshWithBone();
            smr1Mesh.AddBlendShapeFrame("test", 100, TestUtils.NewCubeBlendShapeFrame((1, Vector3.up)), null, null);
            smr1.sharedMesh = smr1Mesh;
            smr1.bones = new[] { bone1.transform };
            smr1.rootBone = root.transform;
            smr1.probeAnchor = root.transform;
            smr1.localBounds = new Bounds(Vector3.zero, Vector3.one);
            var otherAnimatorObject = Utils.NewGameObject("OtherAnimator", avatar.transform);
            var otherAnimator = otherAnimatorObject.AddComponent<Animator>();
            var smr2Object = Utils.NewGameObject("SMR2", otherAnimatorObject.transform);
            var smr2 = smr2Object.AddComponent<SkinnedMeshRenderer>();
            var smr2Mesh = TestUtils.NewCubeMeshWithBone();
            smr2Mesh.AddBlendShapeFrame("test", 100, TestUtils.NewCubeBlendShapeFrame((2, Vector3.up)), null, null);
            smr2.sharedMesh = smr2Mesh;
            smr2.bones = new[] { bone2.transform };
            smr2.rootBone = root.transform;
            smr2.probeAnchor = root.transform;
            smr2.localBounds = new Bounds(Vector3.zero, Vector3.one);

            TestUtils.SetFxLayer(avatar, 
            new AnimatorControllerBuilder("RootAnimator")
                .AddLayer("Test", b => b
                    .NewClipState("Test", c => c
                        .AddPropertyBinding("SMR0", typeof(SkinnedMeshRenderer), "blendShape.test")))
                .Build());

            otherAnimator.runtimeAnimatorController = new AnimatorControllerBuilder("OtherAnimator")
                .AddLayer("Test", b => b
                    .NewClipState("Test", c => c
                        .AddPropertyBinding("SMR2", typeof(SkinnedMeshRenderer), "blendShape.test")))
                .Build();

            AvatarProcessor.ProcessAvatar(avatar);

            var renderers = avatar.GetComponentsInChildren<SkinnedMeshRenderer>();
            Assert.That(renderers, Has.Length.EqualTo(1));
            var afterMerged = renderers[0];
            Assert.That(afterMerged.transform.IsChildOf(otherAnimator.transform), Is.True);
        }

        [Test]
        public void Issue1741_AutoMergeSkinnedMesh_SingleAnimator_Toggle()
        {
            // SMR0 is animated by root animator, SMR1 is not animated,
            // SMR2 is animated by other animator thus moved under the animator
            var avatar = TestUtils.NewAvatar();
            avatar.AddComponent<TraceAndOptimize>();
            var armature = Utils.NewGameObject("Armature", avatar.transform);
            var root = Utils.NewGameObject("Root", armature.transform);
            var bone0 = Utils.NewGameObject("Bone0", root.transform);
            var bone1 = Utils.NewGameObject("Bone1", root.transform);
            var bone2 = Utils.NewGameObject("Bone2", root.transform);
            var smr0Object = Utils.NewGameObject("SMR0", avatar.transform);
            var smr0 = smr0Object.AddComponent<SkinnedMeshRenderer>();
            var smr0Mesh = TestUtils.NewCubeMeshWithBone();
            smr0Mesh.AddBlendShapeFrame("test", 100, TestUtils.NewCubeBlendShapeFrame((0, Vector3.up)), null, null);
            smr0.sharedMesh = smr0Mesh;
            smr0.bones = new[] { bone0.transform };
            smr0.rootBone = root.transform;
            smr0.probeAnchor = root.transform;
            smr0.localBounds = new Bounds(Vector3.zero, Vector3.one);
            var smr1Object = Utils.NewGameObject("SMR1", avatar.transform);
            var smr1 = smr1Object.AddComponent<SkinnedMeshRenderer>();
            var smr1Mesh = TestUtils.NewCubeMeshWithBone();
            smr1Mesh.AddBlendShapeFrame("test", 100, TestUtils.NewCubeBlendShapeFrame((1, Vector3.up)), null, null);
            smr1.sharedMesh = smr1Mesh;
            smr1.bones = new[] { bone1.transform };
            smr1.rootBone = root.transform;
            smr1.probeAnchor = root.transform;
            smr1.localBounds = new Bounds(Vector3.zero, Vector3.one);
            var otherAnimatorObject = Utils.NewGameObject("OtherAnimator", avatar.transform);
            var otherAnimator = otherAnimatorObject.AddComponent<Animator>();
            var smr2Object = Utils.NewGameObject("SMR2", otherAnimatorObject.transform);
            var smr2 = smr2Object.AddComponent<SkinnedMeshRenderer>();
            var smr2Mesh = TestUtils.NewCubeMeshWithBone();
            smr2Mesh.AddBlendShapeFrame("test", 100, TestUtils.NewCubeBlendShapeFrame((2, Vector3.up)), null, null);
            smr2.sharedMesh = smr2Mesh;
            smr2.bones = new[] { bone2.transform };
            smr2.rootBone = root.transform;
            smr2.probeAnchor = root.transform;
            smr2.localBounds = new Bounds(Vector3.zero, Vector3.one);

            TestUtils.SetFxLayer(avatar, 
            new AnimatorControllerBuilder("RootAnimator")
                .AddLayer("Test", b => b
                    .NewClipState("Test", c => c
                        .AddPropertyBinding("SMR0", typeof(SkinnedMeshRenderer), "blendShape.test")))
                .AddLayer("Test", b => b
                    .NewClipState("Test", c => c
                        .AddPropertyBinding("SMR0", typeof(SkinnedMeshRenderer), "m_Enabled",
                            AnimationCurve.Linear(0, 0, 1, 1))
                        .AddPropertyBinding("SMR1", typeof(SkinnedMeshRenderer), "m_Enabled",
                            AnimationCurve.Linear(0, 0, 1, 1))
                        .AddPropertyBinding("OtherAnimator/SMR2", typeof(SkinnedMeshRenderer), "m_Enabled",
                            AnimationCurve.Linear(0, 0, 1, 1))))
                .Build());

            otherAnimator.runtimeAnimatorController = new AnimatorControllerBuilder("OtherAnimator")
                .AddLayer("Test", b => b
                    .NewClipState("Test", c => c
                        .AddPropertyBinding("SMR2", typeof(SkinnedMeshRenderer), "blendShape.test")))
                .Build();

            AvatarProcessor.ProcessAvatar(avatar);

            var renderers = avatar.GetComponentsInChildren<SkinnedMeshRenderer>();
            Assert.That(renderers, Has.Length.EqualTo(1));
            var afterMerged = renderers[0];
            Assert.That(afterMerged.transform.IsChildOf(otherAnimator.transform), Is.True);
        }

        [Test]
        public void Issue1741_AutoMergeSkinnedMesh_MultipleAnimator_NoToggle()
        {
            // SMR0 is not animated, SMR1 is animated by root animator,
            // SMR2 and SMR3 is animated by non-root animator
            // SMR4 and SMR5 is animated by non-root animator
            var avatar = TestUtils.NewAvatar();
            avatar.AddComponent<TraceAndOptimize>();
            var armature = Utils.NewGameObject("Armature", avatar.transform);
            var root = Utils.NewGameObject("Root", armature.transform);
            NewRenderer("SMR0", 0, avatar);
            NewRenderer("SMR1", 1, avatar);
            var otherAnimator0Object = Utils.NewGameObject("OtherAnimator0", avatar.transform);
            var otherAnimator0 = otherAnimator0Object.AddComponent<Animator>();
            var otherAnimator1Object = Utils.NewGameObject("OtherAnimator1", avatar.transform);
            var otherAnimator1 = otherAnimator1Object.AddComponent<Animator>();
            NewRenderer("SMR2", 2, otherAnimator0Object);
            NewRenderer("SMR3", 3, otherAnimator0Object);
            NewRenderer("SMR4", 4, otherAnimator1Object);
            NewRenderer("SMR5", 5, otherAnimator1Object);

            TestUtils.SetFxLayer(avatar, 
            new AnimatorControllerBuilder("RootAnimator")
                .AddLayer("Test", b => b
                    .NewClipState("Test", c => c
                        .AddPropertyBinding("SMR0", typeof(SkinnedMeshRenderer), "blendShape.test")))
                .Build());

            otherAnimator0.runtimeAnimatorController = new AnimatorControllerBuilder("OtherAnimator0")
                .AddLayer("Test", b => b
                    .NewClipState("Test", c => c
                        .AddPropertyBinding("SMR2", typeof(SkinnedMeshRenderer), "blendShape.test")
                        .AddPropertyBinding("SMR3", typeof(SkinnedMeshRenderer), "blendShape.test")))
                .Build();

            otherAnimator1.runtimeAnimatorController = new AnimatorControllerBuilder("OtherAnimator1")
                .AddLayer("Test", b => b
                    .NewClipState("Test", c => c
                        .AddPropertyBinding("SMR4", typeof(SkinnedMeshRenderer), "blendShape.test")
                        .AddPropertyBinding("SMR5", typeof(SkinnedMeshRenderer), "blendShape.test")))
                .Build();

            AvatarProcessor.ProcessAvatar(avatar);

            var renderers = avatar.GetComponentsInChildren<SkinnedMeshRenderer>();
            Assert.That(renderers, Has.Length.EqualTo(2));
            var afterMerged0 = renderers[0];
            var afterMerged1 = renderers[1];
            Assert.That(afterMerged0.transform.IsChildOf(otherAnimator0.transform), Is.True);
            Assert.That(afterMerged1.transform.IsChildOf(otherAnimator1.transform), Is.True);

            GameObject NewRenderer(string name, int index, GameObject parent)
            {
                var smrObject = Utils.NewGameObject(name, parent.transform);
                var smr = smrObject.AddComponent<SkinnedMeshRenderer>();
                var smrMesh = TestUtils.NewCubeMeshWithBone();
                smrMesh.AddBlendShapeFrame("test", 100, TestUtils.NewCubeBlendShapeFrame((index, Vector3.up)), null, null);
                smr.sharedMesh = smrMesh;
                smr.bones = new[] { root.transform };
                smr.rootBone = root.transform;
                smr.probeAnchor = root.transform;
                smr.localBounds = new Bounds(Vector3.zero, Vector3.one);
                return smrObject;
            }
        }

        // While fixing this issue, we introduced a bug in the logic for selecting the
        // innermost animator: we mistakenly selected the outermost animator instead.
        // This test verifies that the bug does not reappear in future versions.
        [Test]
        public void Issue1741_AutoMergeSkinnedMesh_SingleAnimator_AllRenderersAreBoth()
        {
            // SMR0 is not animated, SMR1 is animated by root animator,
            // SMR2 is animated by other animator thus moved under the animator
            var avatar = TestUtils.NewAvatar();
            avatar.AddComponent<TraceAndOptimize>();
            var armature = Utils.NewGameObject("Armature", avatar.transform);
            var root = Utils.NewGameObject("Root", armature.transform);
            NewRenderer("SMR0", 0, avatar);
            NewRenderer("SMR1", 1, avatar);
            var otherAnimatorObject = Utils.NewGameObject("OtherAnimator", avatar.transform);
            var otherAnimator = otherAnimatorObject.AddComponent<Animator>();
            NewRenderer("SMR2", 2, otherAnimatorObject);

            TestUtils.SetFxLayer(avatar, 
            new AnimatorControllerBuilder("RootAnimator")
                .AddLayer("Test", b => b
                    .NewClipState("Test", c => c
                        .AddPropertyBinding("SMR0", typeof(SkinnedMeshRenderer), "blendShape.test", AnimationCurve.Linear(0, 0, 1, 1))
                        .AddPropertyBinding("SMR1", typeof(SkinnedMeshRenderer), "blendShape.test", AnimationCurve.Linear(0, 0, 1, 1))
                        .AddPropertyBinding("OtherAnimator/SMR2", typeof(SkinnedMeshRenderer), "blendShape.test", AnimationCurve.Linear(0, 0, 1, 1))))
                .Build());

            otherAnimator.runtimeAnimatorController = new AnimatorControllerBuilder("OtherAnimator")
                .AddLayer("Test", b => b
                    .NewClipState("Test", c => c
                        .AddPropertyBinding("SMR2", typeof(SkinnedMeshRenderer), "blendShape.test1", AnimationCurve.Linear(0, 0, 1, 1))))
                .Build();

            AvatarProcessor.ProcessAvatar(avatar);

            var renderers = avatar.GetComponentsInChildren<SkinnedMeshRenderer>();
            Assert.That(renderers, Has.Length.EqualTo(1));
            var afterMerged = renderers[0];
            Assert.That(afterMerged.transform.IsChildOf(otherAnimator.transform), Is.True);

            GameObject NewRenderer(string name, int index, GameObject parent)
            {
                var smrObject = Utils.NewGameObject(name, parent.transform);
                var smr = smrObject.AddComponent<SkinnedMeshRenderer>();
                var smrMesh = TestUtils.NewCubeMeshWithBone();
                smrMesh.AddBlendShapeFrame("test", 100, TestUtils.NewCubeBlendShapeFrame((index, Vector3.up)), null, null);
                smrMesh.AddBlendShapeFrame("test1", 100, TestUtils.NewCubeBlendShapeFrame((index, Vector3.left)), null, null);
                smr.sharedMesh = smrMesh;
                smr.bones = new[] { root.transform };
                smr.rootBone = root.transform;
                smr.probeAnchor = root.transform;
                smr.localBounds = new Bounds(Vector3.zero, Vector3.one);
                return smrObject;
            }
        }

        [Test]
        public void PR1749_AutoMergeSkinnedMesh_PreserveLayer()
        {
            // preserve layer when auto merging skinned meshes
            const int nonDefaultLayer = 9;

            var avatar = TestUtils.NewAvatar();
            TestUtils.SetFxLayer(avatar, new AnimatorController());
            avatar.AddComponent<TraceAndOptimize>();
            var armature = Utils.NewGameObject("Armature", avatar.transform);
            var root = Utils.NewGameObject("Root", armature.transform);

            NewRenderer("Renderer0");
            NewRenderer("Renderer1");

            AvatarProcessor.ProcessAvatar(avatar);

            var renderers = avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            Assert.That(renderers, Has.Length.EqualTo(1));
            Assert.That(renderers[0].gameObject.layer, Is.EqualTo(nonDefaultLayer));

            void NewRenderer(string name)
            {
                var smrObject = Utils.NewGameObject(name, avatar.transform);
                smrObject.layer = nonDefaultLayer;

                var smr = smrObject.AddComponent<SkinnedMeshRenderer>();
                var smrMesh = TestUtils.NewCubeMeshWithBone();
                smr.sharedMesh = smrMesh;
                smr.bones = new[] { root.transform };
                smr.rootBone = root.transform;
                smr.probeAnchor = root.transform;
                smr.localBounds = new Bounds(Vector3.zero, Vector3.one);
            }
        }

        [Test]
        public void Issue1777MergeSmrMergeSameNameSameCurveWithDifferentKeySettings()
        {
            // mesh A and B has blendShape named "BlendShape" and merged to single mesh with manually configured MergeSMR
            // Animation targeting A.BlendShape and B.BlendShape have curves with same behavior, but different keyframe options
            var avatar = TestUtils.NewAvatar();
            var meshA = TestUtils.NewCubeMesh();
            meshA.AddBlendShapeFrame("BlendShape", 100f, TestUtils.NewCubeBlendShapeFrame((0, Vector3.up)), null, null);
            var meshB = TestUtils.NewCubeMesh();
            meshB.AddBlendShapeFrame("BlendShape", 100f, TestUtils.NewCubeBlendShapeFrame((0, Vector3.up)), null, null);
            var goA = Utils.NewGameObject("MeshA", avatar.transform);
            var goB = Utils.NewGameObject("MeshB", avatar.transform);
            var smrA = goA.AddComponent<SkinnedMeshRenderer>();
            var smrB = goB.AddComponent<SkinnedMeshRenderer>();
            smrA.sharedMesh = meshA;
            smrB.sharedMesh = meshB;
            var mergeSMRGO = Utils.NewGameObject("MergeSMR", avatar.transform);
            var mergeSMRRenderer = mergeSMRGO.AddComponent<SkinnedMeshRenderer>();
            var mergeSMR = mergeSMRGO.AddComponent<MergeSkinnedMesh>();
            mergeSMR.blendShapeMode = MergeSkinnedMesh.BlendShapeMode.MergeSameName;
            mergeSMR.renderersSet.SetValueNonPrefab(new[] { smrA, smrB });
            mergeSMRRenderer.probeAnchor = mergeSMR.transform;
            mergeSMRRenderer.rootBone = mergeSMR.transform;

            var curveA = new AnimationCurve(new Keyframe(0, 0), new Keyframe(1, 100));
            var curveB = new AnimationCurve(curveA.keys)
                { preWrapMode = curveA.preWrapMode, postWrapMode = curveA.postWrapMode };

            // curveB has broken, free tangents, which is the case with Modular Avatar 1.18.0..=1.18.1
            for (var i = 0; i < curveB.length; i++)
            {
                AnimationUtility.SetKeyBroken(curveB, i, true);
                AnimationUtility.SetKeyLeftTangentMode(curveB, i, AnimationUtility.TangentMode.Free);
                AnimationUtility.SetKeyRightTangentMode(curveB, i, AnimationUtility.TangentMode.Free);
            }

            TestUtils.SetFxLayer(avatar, new AnimatorControllerBuilder("")
                .AddLayer("Base Layer", sm =>
                {
                    sm.NewClipState("AnimateBlendShapes", clip => clip
                        .AddPropertyBinding("MeshA", typeof(SkinnedMeshRenderer), "blendShape.BlendShape", curveA)
                        .AddPropertyBinding("MeshB", typeof(SkinnedMeshRenderer), "blendShape.BlendShape", curveB));
                })
                .Build());

            LogTestUtility.Test(_ =>
            {
                AvatarProcessor.ProcessAvatar(avatar);
            });

            // if no error is reported, test is passed
        }

        [Test]
        public void Issue1779MeshFilterMeshIsAnimatable()
        {
            // MeshFilter.m_Mesh is animatable. prior AAO ignores that and MeshRenderer-MeshFilter pair was removed.
            var avatar = TestUtils.NewAvatar();
            avatar.AddComponent<TraceAndOptimize>();
            var meshA = TestUtils.NewCubeMesh();
            var goA = Utils.NewGameObject("MeshA", avatar.transform);
            var mrA = goA.AddComponent<MeshRenderer>();
            var mfA = goA.AddComponent<MeshFilter>();
            mfA.mesh = null;

            TestUtils.SetFxLayer(avatar, new AnimatorControllerBuilder("")
                .AddLayer("Base Layer", sm =>
                {
                    sm.NewClipState("AnimateMesh", clip => clip
                        .AddObjectReferenceBinding("MeshA", typeof(MeshFilter), "m_Mesh", (0f, meshA)));
                })
                .Build());

            LogTestUtility.Test(_ =>
            {
                AvatarProcessor.ProcessAvatar(avatar);
            });

            Assert.That(mfA != null, "mfA is not destroyed");
            Assert.That(mrA != null, "mrA is not destroyed");
        }

#if AAO_VRCSDK3_AVATARS
        [Test]
        public void Issue1798_MergePhysBoneCollider_InitialActiveness_DisabledByEnable()
        {
            var avatar = TestUtils.NewAvatar();
            avatar.AddComponent<TraceAndOptimize>();
            TestUtils.SetFxLayer(avatar, new AnimatorControllerBuilder("").Build());

            var physBone0 = Utils.NewGameObject("VRCPhysBone0", avatar.transform);
            var physBone0Component = physBone0.AddComponent<VRCPhysBone>();
            var physBone0Child = Utils.NewGameObject("VRCPhysBone0_Child", physBone0.transform);
            physBone0Child.transform.position = Vector3.up;
            physBone0Child.AddComponent<SkinnedMeshRenderer>().sharedMesh = TestUtils.NewCubeMesh();

            var physBone1 = Utils.NewGameObject("VRCPhysBone1", avatar.transform);
            var physBone1Component = physBone1.AddComponent<VRCPhysBone>();
            var physBone1Child = Utils.NewGameObject("VRCPhysBone1_Child", physBone1.transform);
            physBone1Child.transform.position = Vector3.up;
            physBone1Child.AddComponent<SkinnedMeshRenderer>().sharedMesh = TestUtils.NewCubeMesh();

            var vrcPhysBoneCollider0 = Utils.NewGameObject("VRCPhysBoneCollider0", avatar.transform).AddComponent<VRCPhysBoneCollider>();
            var vrcPhysBoneCollider1 = Utils.NewGameObject("VRCPhysBoneCollider1", avatar.transform).AddComponent<VRCPhysBoneCollider>();

            vrcPhysBoneCollider0.enabled = false;

            physBone0Component.colliders.Add(vrcPhysBoneCollider0);
            physBone1Component.colliders.Add(vrcPhysBoneCollider1);

            LogTestUtility.Test(_ =>
            {
                AvatarProcessor.ProcessAvatar(avatar);
            });

            Assert.That(physBone0Component.colliders[0] == null, "Disabled PB should be removed");
            Assert.That(physBone1Component.colliders[0] != null, "Active PB should not be removed");
        }

        [Test]
        public void Issue1798_MergePhysBoneCollider_InitialActiveness_InactiveParent()
        {
            var avatar = TestUtils.NewAvatar();
            avatar.AddComponent<TraceAndOptimize>();
            TestUtils.SetFxLayer(avatar, new AnimatorControllerBuilder("").Build());

            var physBone0 = Utils.NewGameObject("VRCPhysBone0", avatar.transform);
            var physBone0Component = physBone0.AddComponent<VRCPhysBone>();
            var physBone0Child = Utils.NewGameObject("VRCPhysBone0_Child", physBone0.transform);
            physBone0Child.transform.position = Vector3.up;
            physBone0Child.AddComponent<SkinnedMeshRenderer>().sharedMesh = TestUtils.NewCubeMesh();

            var physBone1 = Utils.NewGameObject("VRCPhysBone1", avatar.transform);
            var physBone1Component = physBone1.AddComponent<VRCPhysBone>();
            var physBone1Child = Utils.NewGameObject("VRCPhysBone1_Child", physBone1.transform);
            physBone1Child.transform.position = Vector3.up;
            physBone1Child.AddComponent<SkinnedMeshRenderer>().sharedMesh = TestUtils.NewCubeMesh();

            var vrcPhysBoneCollider0 = Utils.NewGameObject("VRCPhysBoneCollider0", avatar.transform).AddComponent<VRCPhysBoneCollider>();
            var vrcPhysBoneCollider1 = Utils.NewGameObject("VRCPhysBoneCollider1", avatar.transform).AddComponent<VRCPhysBoneCollider>();

            vrcPhysBoneCollider0.gameObject.SetActive(false);

            physBone0Component.colliders.Add(vrcPhysBoneCollider0);
            physBone1Component.colliders.Add(vrcPhysBoneCollider1);

            LogTestUtility.Test(_ =>
            {
                AvatarProcessor.ProcessAvatar(avatar);
            });

            Assert.That(physBone0Component.colliders[0] == null, "Disabled PB should be removed");
            Assert.That(physBone1Component.colliders[0] != null, "Active PB should not be removed");
        }

        [Test]
        public void Issue1798_MergePhysBoneCollider_InitialActiveness_FirstActiveAndFollowingNonActive()
        {
            var avatar = TestUtils.NewAvatar();
            avatar.AddComponent<TraceAndOptimize>();
            TestUtils.SetFxLayer(avatar, new AnimatorControllerBuilder("").Build());

            var physBone0 = Utils.NewGameObject("VRCPhysBone0", avatar.transform);
            var physBone0Component = physBone0.AddComponent<VRCPhysBone>();
            var physBone0Child = Utils.NewGameObject("VRCPhysBone0_Child", physBone0.transform);
            physBone0Child.transform.position = Vector3.up;
            physBone0Child.AddComponent<SkinnedMeshRenderer>().sharedMesh = TestUtils.NewCubeMesh();

            var physBone1 = Utils.NewGameObject("VRCPhysBone1", avatar.transform);
            var physBone1Component = physBone1.AddComponent<VRCPhysBone>();
            var physBone1Child = Utils.NewGameObject("VRCPhysBone1_Child", physBone1.transform);
            physBone1Child.transform.position = Vector3.up;
            physBone1Child.AddComponent<SkinnedMeshRenderer>().sharedMesh = TestUtils.NewCubeMesh();

            var vrcPhysBoneCollider0 = Utils.NewGameObject("VRCPhysBoneCollider0", avatar.transform).AddComponent<VRCPhysBoneCollider>();
            var vrcPhysBoneCollider1 = Utils.NewGameObject("VRCPhysBoneCollider1", avatar.transform).AddComponent<VRCPhysBoneCollider>();

            vrcPhysBoneCollider1.gameObject.SetActive(false);

            physBone0Component.colliders.Add(vrcPhysBoneCollider0);
            physBone1Component.colliders.Add(vrcPhysBoneCollider1);

            LogTestUtility.Test(_ =>
            {
                AvatarProcessor.ProcessAvatar(avatar);
            });

            Assert.That(physBone0Component.colliders[0] != null, "Active PB should not be removed");
            Assert.That(physBone1Component.colliders[0] == null
                        || !physBone1Component.colliders[0].isActiveAndEnabled, "Disabled PB should be removed or disabled");
        }
#endif

        [Test]
        public void PR1803_AutoMergeSMR_Removes_Renderer_External_Dependency()
        {
            var avatar = TestUtils.NewAvatar();
            avatar.AddComponent<TraceAndOptimize>();
            var renderer0GameObject = Utils.NewGameObject("Renderer0", avatar.transform);
            var renderer1GameObject = Utils.NewGameObject("Renderer1", avatar.transform);
            var renderer0 = renderer0GameObject.AddComponent<SkinnedMeshRenderer>();
            var renderer1 = renderer1GameObject.AddComponent<SkinnedMeshRenderer>();

            var rootBone = Utils.NewGameObject("RootBone", avatar.transform);
            renderer0.rootBone = renderer0.probeAnchor = rootBone.transform;
            renderer1.rootBone = renderer1.probeAnchor = rootBone.transform;
            renderer0.bones = new[] { rootBone.transform };
            renderer1.bones = new[] { rootBone.transform };
            renderer0.localBounds = new Bounds(Vector3.zero, Vector3.one);
            renderer1.localBounds = new Bounds(Vector3.zero, Vector3.one);

            renderer0.sharedMesh = TestUtils.NewCubeMeshWithBone();
            renderer0.material = new Material(Shader.Find("Standard"));
            renderer1.sharedMesh = TestUtils.NewCubeMeshWithBone();
            renderer1.material = new Material(Shader.Find("Standard"));

            var testComponent = avatar.AddComponent<DependencyTestComponent>();
            testComponent.dependant.Add(renderer0);
            testComponent.dependant.Add(renderer1);

            TestUtils.SetFxLayer(avatar, new AnimatorControllerBuilder("").Build());

            AvatarProcessor.ProcessAvatar(avatar);

            Assert.That(renderer0 == null, "renderer0 == null");
            Assert.That(renderer1 == null, "renderer1 == null");

            Assert.That(testComponent != null, "testComponent != null");
        }

        [Test]
        public void PR1803_MergeSMR_Removes_Renderer_External_Dependency()
        {
            var avatar = TestUtils.NewAvatar();
            avatar.AddComponent<TraceAndOptimize>();
            var renderer0GameObject = Utils.NewGameObject("Renderer0", avatar.transform);
            var renderer1GameObject = Utils.NewGameObject("Renderer1", avatar.transform);
            var mergeGameObject = Utils.NewGameObject("Merge", avatar.transform);
            var renderer0 = renderer0GameObject.AddComponent<SkinnedMeshRenderer>();
            var renderer1 = renderer1GameObject.AddComponent<SkinnedMeshRenderer>();
            var mergeRenderer = mergeGameObject.AddComponent<SkinnedMeshRenderer>();
            var mergeSMR = mergeGameObject.AddComponent<MergeSkinnedMesh>();

            var rootBone = Utils.NewGameObject("RootBone", avatar.transform);
            renderer0.rootBone = renderer0.probeAnchor = rootBone.transform;
            renderer1.rootBone = renderer1.probeAnchor = rootBone.transform;
            mergeRenderer.rootBone = mergeRenderer.probeAnchor = rootBone.transform;
            renderer0.bones = new[] { rootBone.transform };
            renderer1.bones = new[] { rootBone.transform };
            renderer0.localBounds = new Bounds(Vector3.zero, Vector3.one);
            renderer1.localBounds = new Bounds(Vector3.zero, Vector3.one);

            renderer0.sharedMesh = TestUtils.NewCubeMeshWithBone();
            renderer0.material = new Material(Shader.Find("Standard"));
            renderer1.sharedMesh = TestUtils.NewCubeMeshWithBone();
            renderer1.material = new Material(Shader.Find("Standard"));

            mergeSMR.renderersSet.AddRange(new[] { renderer0, renderer1 });

            var testComponent = avatar.AddComponent<DependencyTestComponent>();
            testComponent.dependant.Add(renderer0);
            testComponent.dependant.Add(renderer1);

            TestUtils.SetFxLayer(avatar, new AnimatorControllerBuilder("").Build());

            AvatarProcessor.ProcessAvatar(avatar);

            Assert.That(renderer0 == null, "renderer0 == null");
            Assert.That(renderer1 == null, "renderer1 == null");

            Assert.That(testComponent != null, "testComponent != null");
        }

#if AAO_VRCSDK3_AVATARS_MATERIAL_CONTACTS_AND_ADVANCED_PROXIMITY
        // https://github.com/anatawa12/AvatarOptimizer/issues/1806
        [TestCase(false)]
        [TestCase(true)]
        public void Issue1806_MaterialContactsMergeOnlyCommonTargets(bool skipMaterialAnimation)
        {
            var avatar = TestUtils.NewAvatar();
            avatar.AddComponent<TraceAndOptimize>().debugOptions.skipMergeMaterialAnimatingSkinnedMesh = skipMaterialAnimation;
            TestUtils.SetFxLayer(avatar, new AnimatorControllerBuilder("").Build());
            var bone = Utils.NewGameObject("Bone", avatar.transform).transform;
            var material = new Material(Shader.Find("Standard"));
            SkinnedMeshRenderer NewRenderer(string name)
            {
                var smr = Utils.NewGameObject(name, avatar.transform).AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = TestUtils.NewCubeMeshWithBone();
                smr.sharedMaterial = material;
                smr.bones = new[] { bone };
                smr.rootBone = smr.probeAnchor = bone;
                smr.localBounds = new Bounds(Vector3.zero, Vector3.one);
                return smr;
            }

            ContactReceiver Receiver(string name, params Renderer[] targets)
            {
                var receiver = Utils.NewGameObject(name, avatar.transform)
                    .AddComponent<VRC.SDK3.Dynamics.Contact.Components.VRCContactReceiver>();
                receiver.parameter = "";
                receiver.separateShaderParameter = "Shared";
                receiver.writeToMaterials = true;
                receiver.shaderTargetRenderers = targets;
                return receiver;
            }

            var a = NewRenderer("A");
            var b = NewRenderer("B");
            var c = NewRenderer("C");
            var d = NewRenderer("D");
            // Only the first four slots are active. Neither a null nor a duplicate may promote D into range.
            var first = Receiver("First", a, b, null, b, d);
            var second = Receiver("Second", c); // Same property names, independent contact data.

            AvatarProcessor.ProcessAvatar(avatar);

            var renderers = avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            Assert.That(renderers, Has.Length.EqualTo(skipMaterialAnimation ? 4 : 3));
            Assert.That(first != null && second != null, "Shader-only receivers must survive optimization");
            var slots = first.shaderTargetRenderers;
            Assert.That(slots, Has.Length.EqualTo(5));
            Assert.That(slots[0] != null && slots[1] != null);
            Assert.That(slots[0] == slots[1], Is.EqualTo(!skipMaterialAnimation));
            Assert.That(slots[2] == null);
            Assert.That(slots[3], Is.EqualTo(slots[1]));
            Assert.That(slots[4], Is.EqualTo(d));
            Assert.That(second.shaderTargetRenderers[0], Is.EqualTo(c));
            Assert.That(renderers, Does.Contain(d));
            Assert.That(renderers, Does.Contain(c));
            Assert.That(slots[0], Is.Not.EqualTo(c));
            Assert.That(slots[0], Is.Not.EqualTo(d));
        }
#endif

        // Animations of Animator with "Nested Armature" are bound relative to Animator.avatarRoot,
        // which is a descendant of the Animator. AAO should map animation paths relative to it.
        [Test]
        public void PR1832_NestedArmatureChildAnimatorAnimationPathsAreRelativeToAvatarRoot()
        {
            var avatar = TestUtils.NewAvatar();
            TestUtils.SetFxLayer(avatar, new AnimatorController());
            avatar.AddComponent<TraceAndOptimize>();

            // Gimmick (Animator)
            //  `- Model
            //      `- Armature
            //          +- Hips
            //          |   ... (humanoid armature)
            //          `- Intermediate (MergeBone)
            //              `- Target (Mesh Renderer)
            var gimmick = Utils.NewGameObject("Gimmick", avatar.transform);
            var model = Utils.NewGameObject("Model", gimmick.transform);
            var hips = CreateHumanoidArmature(model.transform);
            var intermediate = Utils.NewGameObject("Intermediate", hips);
            var target = Utils.NewGameObject("Target", intermediate.transform);
            target.AddComponent<MeshFilter>().sharedMesh = TestUtils.NewCubeMesh();
            target.AddComponent<MeshRenderer>().sharedMaterial = new Material(Shader.Find("Standard"));
            // keep the name of Target to check the path
            intermediate.AddComponent<MergeBone>().avoidNameConflict = false;

            var animator = gimmick.AddComponent<Animator>();
            animator.avatar = BuildHumanAvatar(model);
            Assert.That(animator.isHuman, "precondition: humanoid");
            Assert.That(animator.avatarRoot, Is.EqualTo(model.transform), "precondition: nested armature");
            animator.runtimeAnimatorController = new AnimatorControllerBuilder("Gimmick")
                .AddLayer("Base", layer => layer
                    .NewClipState("Toggle", clip => clip
                        // animates to active (initial value) since T&O removes always inactive objects
                        .AddPropertyBinding("Armature/Hips/Intermediate/Target", typeof(GameObject), "m_IsActive",
                            AnimationCurve.Constant(0, 1, 1))
                        // humanoid curves target the Animator itself with the root path
                        .AddPropertyBinding("", typeof(Animator), "RootT.x", AnimationCurve.Constant(0, 1, 1))
                        .AddPropertyBinding("", typeof(Animator), "Spine Front-Back",
                            AnimationCurve.Constant(0, 1, 0.5f))))
                .Build();

            LogTestUtility.Test(_ => AvatarProcessor.ProcessAvatar(avatar));

            Assert.That(intermediate == null, "Intermediate should be merged by MergeBone");
            Assert.That(target != null, "Target should not be removed");
            Assert.That(target.transform.parent, Is.EqualTo(hips));

            var resultController = (AnimatorController)animator.runtimeAnimatorController;
            var resultClip = (AnimationClip)resultController.layers[0].stateMachine.states[0].state.motion;
            var bindings = AnimationUtility.GetCurveBindings(resultClip);
            Assert.That(bindings.Select(x => (x.path, x.type, x.propertyName)), Is.EquivalentTo(new[]
            {
                ("Armature/Hips/Target", typeof(GameObject), "m_IsActive"),
                ("", typeof(Animator), "RootT.x"),
                ("", typeof(Animator), "Spine Front-Back"),
            }));

            // Creates Armature / Hips / ... with T-pose humanoid bones under the root, and returns Hips.
            // The names of GameObjects are the names of HumanBodyBones.
            static Transform CreateHumanoidArmature(Transform root)
            {
                var armature = Utils.NewGameObject("Armature", root).transform;

                Transform Bone(HumanBodyBones bone, Transform parent, float x, float y)
                {
                    var transform = Utils.NewGameObject(bone.ToString(), parent).transform;
                    transform.localPosition = new Vector3(x, y, 0);
                    return transform;
                }

                var hips = Bone(HumanBodyBones.Hips, armature, 0, 1);
                var spine = Bone(HumanBodyBones.Spine, hips, 0, 0.1f);
                var chest = Bone(HumanBodyBones.Chest, spine, 0, 0.15f);
                var neck = Bone(HumanBodyBones.Neck, chest, 0, 0.2f);
                Bone(HumanBodyBones.Head, neck, 0, 0.1f);

                foreach (var (side, sign) in new[] { ("Left", -1f), ("Right", 1f) })
                {
                    HumanBodyBones Sided(string name) => (HumanBodyBones)Enum.Parse(typeof(HumanBodyBones), side + name);

                    var upperLeg = Bone(Sided("UpperLeg"), hips, sign * 0.1f, -0.05f);
                    var lowerLeg = Bone(Sided("LowerLeg"), upperLeg, 0, -0.4f);
                    Bone(Sided("Foot"), lowerLeg, 0, -0.4f);

                    var shoulder = Bone(Sided("Shoulder"), chest, sign * 0.05f, 0.15f);
                    var upperArm = Bone(Sided("UpperArm"), shoulder, sign * 0.1f, 0);
                    var lowerArm = Bone(Sided("LowerArm"), upperArm, sign * 0.25f, 0);
                    Bone(Sided("Hand"), lowerArm, sign * 0.25f, 0);
                }

                return hips;
            }

            static Avatar BuildHumanAvatar(GameObject root)
            {
                var transforms = root.GetComponentsInChildren<Transform>(true);
                var human = transforms
                    .Where(t => Enum.TryParse<HumanBodyBones>(t.name, out _))
                    .Select(t => new HumanBone
                    {
                        boneName = t.name,
                        humanName = HumanTrait.BoneName[(int)Enum.Parse(typeof(HumanBodyBones), t.name)],
                        limit = new HumanLimit { useDefaultValues = true },
                    })
                    .ToArray();
                var skeleton = transforms
                    .Select(t => new SkeletonBone
                    {
                        name = t.name,
                        position = t.localPosition,
                        rotation = t.localRotation,
                        scale = t.localScale,
                    })
                    .ToArray();

                var avatar = AvatarBuilder.BuildHumanAvatar(root, new HumanDescription
                {
                    human = human,
                    skeleton = skeleton,
                    upperArmTwist = 0.5f,
                    lowerArmTwist = 0.5f,
                    upperLegTwist = 0.5f,
                    lowerLegTwist = 0.5f,
                    armStretch = 0.05f,
                    legStretch = 0.05f,
                    feetSpacing = 0,
                    hasTranslationDoF = false,
                });
                Assert.That(avatar.isValid, "precondition: valid humanoid avatar");
                return avatar;
            }
        }

        // The avatarRoot of the Animator with "Nested Armature" should not be merged by automatic MergeBone.
        // Merging the avatarRoot renames its children, so no transforms match the skeleton and the avatarRoot changes.
        // This test uses generic Avatar since humanoid bones keep the avatarRoot as a part of their paths.
        [Test]
        public void PR1832_NestedArmatureAvatarRootIsNotMerged()
        {
            var avatar = TestUtils.NewAvatar();
            TestUtils.SetFxLayer(avatar, new AnimatorController());
            avatar.AddComponent<TraceAndOptimize>();

            // Gimmick (Animator) / Model / Target
            var gimmick = Utils.NewGameObject("Gimmick", avatar.transform);
            var model = Utils.NewGameObject("Model", gimmick.transform);
            var target = Utils.NewGameObject("Target", model.transform);
            target.AddComponent<MeshFilter>().sharedMesh = TestUtils.NewCubeMesh();
            target.AddComponent<MeshRenderer>().sharedMaterial = new Material(Shader.Find("Standard"));

            var animator = gimmick.AddComponent<Animator>();
            animator.avatar = AvatarBuilder.BuildGenericAvatar(model, "");
            Assert.That(animator.avatarRoot, Is.EqualTo(model.transform), "precondition: nested armature");
            animator.runtimeAnimatorController = new AnimatorControllerBuilder("Gimmick")
                .AddLayer("Base", layer => layer
                    .NewClipState("Toggle", clip => clip
                        // animates to active (initial value) since T&O removes always inactive objects
                        .AddPropertyBinding("Target", typeof(GameObject), "m_IsActive",
                            AnimationCurve.Constant(0, 1, 1))))
                .Build();

            LogTestUtility.Test(_ => AvatarProcessor.ProcessAvatar(avatar));

            Assert.That(model != null, "Model (avatarRoot) should not be merged");
            Assert.That(target.transform.parent, Is.EqualTo(model.transform));
            Assert.That(target.name, Is.EqualTo("Target"));
        }

#if AAO_VRCSDK3_AVATARS
        // https://github.com/anatawa12/AvatarOptimizer/issues/1834
        // Viseme settings broken on the original avatar should not be an error, while breaking them with AAO should be an error.
        private static readonly string[] Issue1834VisemeNames = Enumerable
            .Range(0, (int)VRC.SDKBase.VRC_AvatarDescriptor.Viseme.Count).Select(i => $"viseme{i}").ToArray();

        private static (GameObject avatar, VRC.SDK3.Avatars.Components.VRCAvatarDescriptor descriptor, SkinnedMeshRenderer face)
            Issue1834CreateAvatar(string[] visemeBlendShapes)
        {
            var avatar = TestUtils.NewAvatar();
            TestUtils.SetFxLayer(avatar, new AnimatorController());
            avatar.AddComponent<TraceAndOptimize>();

            var mesh = TestUtils.NewCubeMesh();
            foreach (var name in Issue1834VisemeNames)
                mesh.AddBlendShapeFrame(name, 100, TestUtils.NewCubeBlendShapeFrame((0, Vector3.up)), null, null);
            var face = Utils.NewGameObject("Face", avatar.transform).AddComponent<SkinnedMeshRenderer>();
            face.sharedMesh = mesh;

            var descriptor = avatar.GetComponent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
            descriptor.lipSync = VRC.SDKBase.VRC_AvatarDescriptor.LipSyncStyle.VisemeBlendShape;
            descriptor.VisemeSkinnedMesh = face;
            descriptor.VisemeBlendShapes = visemeBlendShapes;
            return (avatar, descriptor, face);
        }

        [Test]
        public void Issue1834_VisemeBlendShapeMissingOnOriginalAvatarIsNotError()
        {
            var visemes = Issue1834VisemeNames.ToArray();
            visemes[1] = "missing";
            visemes[2] = "";
            var (avatar, descriptor, _) = Issue1834CreateAvatar(visemes);

            LogTestUtility.Test(_ => AvatarProcessor.ProcessAvatar(avatar));

            Assert.That(descriptor.VisemeBlendShapes, Is.EqualTo(visemes));
        }

        [Test]
        public void Issue1834_VisemeBlendShapeFrozenByFreezeBlendShapeIsError()
        {
            var visemes = Issue1834VisemeNames.ToArray();
            visemes[1] = "missing";
            var (avatar, _, face) = Issue1834CreateAvatar(visemes);
            face.gameObject.AddComponent<FreezeBlendShape>().shapeKeysSet.SetValueNonPrefab(new[] { visemes[0] });

            LogTestUtility.Test(scope =>
            {
                scope.ExpectError(ErrorSeverity.NonFatal, "FreezeBlendShape:warning:animation");
                scope.ExpectError(ErrorSeverity.Error, "ApplyObjectMapping:VRCAvatarDescriptor:viseme BlendShape Removed");
                AvatarProcessor.ProcessAvatar(avatar);
            });
        }

        [Test]
        public void Issue1834_VisemeBlendShapeAddedByMergeSkinnedMeshIsNotWarned()
        {
            // The viseme mesh is the merge target and has no BlendShapes before merging.
            var (avatar, descriptor, face) = Issue1834CreateAvatar(Issue1834VisemeNames.ToArray());
            var merged = Utils.NewGameObject("Merged", avatar.transform);
            var mergedRenderer = merged.AddComponent<SkinnedMeshRenderer>();
            mergedRenderer.probeAnchor = merged.transform;
            mergedRenderer.rootBone = merged.transform;
            var mergeSkinnedMesh = merged.AddComponent<MergeSkinnedMesh>();
            mergeSkinnedMesh.blendShapeMode = MergeSkinnedMesh.BlendShapeMode.MergeSameName;
            mergeSkinnedMesh.renderersSet.SetValueNonPrefab(new[] { face });
            descriptor.VisemeSkinnedMesh = mergedRenderer;

            LogTestUtility.Test(_ => AvatarProcessor.ProcessAvatar(avatar));

            Assert.That(descriptor.VisemeSkinnedMesh, Is.EqualTo(mergedRenderer));
            Assert.That(descriptor.VisemeBlendShapes, Is.EqualTo(Issue1834VisemeNames));
        }

        private static void Issue1834SetEyelids(VRC.SDK3.Avatars.Components.VRCAvatarDescriptor descriptor,
            SkinnedMeshRenderer renderer, int[] indices)
        {
            descriptor.lipSync = VRC.SDKBase.VRC_AvatarDescriptor.LipSyncStyle.Default;
            // NDMF < 1.8.2 switches lipSync to VisemeBlendShape if VisemeSkinnedMesh is set (bdunderscore/ndmf#668)
            descriptor.VisemeSkinnedMesh = null;
            descriptor.enableEyeLook = true;
            descriptor.customEyeLookSettings.eyelidType = VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.EyelidType.Blendshapes;
            descriptor.customEyeLookSettings.eyelidsSkinnedMesh = renderer;
            descriptor.customEyeLookSettings.eyelidsBlendshapes = indices;
        }

        [Test]
        public void Issue1834_EyelidsBlendShapeOutOfRangeOnOriginalAvatarIsNotError()
        {
            // The eyelids mesh has no BlendShapes on the original avatar, and T&O freezes BlendShapes merged into it.
            var (avatar, descriptor, face) = Issue1834CreateAvatar(Issue1834VisemeNames.ToArray());
            var merged = Utils.NewGameObject("Merged", avatar.transform);
            var mergedRenderer = merged.AddComponent<SkinnedMeshRenderer>();
            mergedRenderer.probeAnchor = merged.transform;
            mergedRenderer.rootBone = merged.transform;
            var mergeSkinnedMesh = merged.AddComponent<MergeSkinnedMesh>();
            mergeSkinnedMesh.blendShapeMode = MergeSkinnedMesh.BlendShapeMode.MergeSameName;
            mergeSkinnedMesh.renderersSet.SetValueNonPrefab(new[] { face });
            Issue1834SetEyelids(descriptor, mergedRenderer, new[] { 0, 1, 2 });

            LogTestUtility.Test(_ => AvatarProcessor.ProcessAvatar(avatar));
        }

        [Test]
        public void Issue1834_EyelidsBlendShapeFrozenByFreezeBlendShapeIsError()
        {
            var (avatar, descriptor, face) = Issue1834CreateAvatar(Issue1834VisemeNames.ToArray());
            Issue1834SetEyelids(descriptor, face, new[] { 0, 1, 2 });
            face.gameObject.AddComponent<FreezeBlendShape>().shapeKeysSet.SetValueNonPrefab(new[] { Issue1834VisemeNames[0] });

            LogTestUtility.Test(scope =>
            {
                scope.ExpectError(ErrorSeverity.NonFatal, "FreezeBlendShape:warning:animation");
                scope.ExpectError(ErrorSeverity.Error, "ApplyObjectMapping:VRCAvatarDescriptor:eyelids BlendShape Removed");
                AvatarProcessor.ProcessAvatar(avatar);
            });
        }
#endif
        #endregion
    }
}

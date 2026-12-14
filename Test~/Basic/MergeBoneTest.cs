using Anatawa12.AvatarOptimizer.AnimatorParsersV2;
using Anatawa12.AvatarOptimizer.ndmf;
using Anatawa12.AvatarOptimizer.Processors;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor.Animations;
using UnityEngine;

#if AAO_VRCSDK3_AVATARS
using VRC.SDK3.Dynamics.PhysBone.Components;
#endif

namespace Anatawa12.AvatarOptimizer.Test
{
    public class MergeBoneTest
    {
        [Test]
        public void ExtremeSmall()
        {
            var epsilonVector3 = new Vector3(float.Epsilon, float.Epsilon, float.Epsilon);
            var root = TestUtils.NewAvatar();
            var merged = Utils.NewGameObject("merged", root.transform);
            merged.transform.localScale = epsilonVector3;

            var identity = Utils.NewGameObject("identity", merged.transform);
            var moved = Utils.NewGameObject("moved", merged.transform);
            moved.transform.localPosition = Vector3.one;

            var transInfo = MergeBoneProcessor.MergeBoneTransParentInfo.Compute(merged.transform, root.transform);

            var identityAfter = transInfo.ComputeInfoFor(identity.transform);
            Assert.That(identityAfter.scale, Is.EqualTo(epsilonVector3));
            Assert.That(identityAfter.position, Is.EqualTo(Vector3.zero));
            Assert.That(identityAfter.rotation, Is.EqualTo(Quaternion.identity));
            
            var movedAfter = transInfo.ComputeInfoFor(moved.transform);
            Assert.That(movedAfter.scale, Is.EqualTo(epsilonVector3));
            Assert.That(movedAfter.position, Is.EqualTo(epsilonVector3));
            Assert.That(movedAfter.rotation, Is.EqualTo(Quaternion.identity));
        }
        
#if AAO_VRCSDK3_AVATARS
        [Test]
        public void IgnoreTransformOfPhysBone()
        {
            var root = TestUtils.NewAvatar();
            var pbRoot = Utils.NewGameObject("merged", root.transform);
            var child = Utils.NewGameObject("child", pbRoot.transform);
            var mergedIgnored = Utils.NewGameObject("mergedIgnored", child.transform);
            var mergedChild = Utils.NewGameObject("mergedChild", mergedIgnored.transform);

            var nonMergedIgnored = Utils.NewGameObject("nonMergedIgnored", child.transform);

            mergedIgnored.AddComponent<MergeBone>();

            var physBone = pbRoot.AddComponent<VRCPhysBone>();

            physBone.ignoreTransforms.Add(mergedIgnored.transform);
            physBone.ignoreTransforms.Add(nonMergedIgnored.transform);

            MergeBoneProcessor.MapIgnoreTransforms(physBone);

            Assert.That(physBone.ignoreTransforms,
                Is.EquivalentTo(new[] { nonMergedIgnored.transform, mergedChild.transform }));
        }
        
        [Test]
        public void NullElementsInIgnoreTransformInPhysBone()
        {
            var root = TestUtils.NewAvatar();
            var destoryed = Utils.NewGameObject("destoryed", root.transform);
            var pbRoot = Utils.NewGameObject("merged", root.transform);
            var child = Utils.NewGameObject("child", pbRoot.transform);
            var mergedIgnored = Utils.NewGameObject("mergedIgnored", child.transform);
            var mergedChild = Utils.NewGameObject("mergedChild", mergedIgnored.transform);

            var nonMergedIgnored = Utils.NewGameObject("nonMergedIgnored", child.transform);

            mergedIgnored.AddComponent<MergeBone>();

            var physBone = pbRoot.AddComponent<VRCPhysBone>();

            physBone.ignoreTransforms.Add(mergedIgnored.transform);
            physBone.ignoreTransforms.Add(nonMergedIgnored.transform);
            physBone.ignoreTransforms.Add(destoryed.transform);
            physBone.ignoreTransforms.Add(null);
            Object.DestroyImmediate(destoryed);

            MergeBoneProcessor.MapIgnoreTransforms(physBone);
        }
        
        [Test]
        public void NullIgnoreTransformListInPhysBone()
        {
            var root = TestUtils.NewAvatar();
            var pbRoot = Utils.NewGameObject("merged", root.transform);
            var physBone = pbRoot.AddComponent<VRCPhysBone>();
            physBone.ignoreTransforms = null;
            MergeBoneProcessor.MapIgnoreTransforms(physBone);
        }
#endif

        // https://github.com/anatawa12/AvatarOptimizer/issues/1838
        [Test]
        public void BlendShapeOfVerticesSharingBuffer()
        {
            var avatar = TestUtils.NewAvatar();
            TestUtils.SetFxLayer(avatar, new AnimatorController());
            var parent = Utils.NewGameObject("parent", avatar.transform);
            parent.transform.localPosition = new Vector3(0, 1, 0);
            var child = Utils.NewGameObject("child", parent.transform);
            child.transform.localPosition = new Vector3(0, 0.5f, 0.2f);
            child.transform.localRotation = Quaternion.Euler(10, 20, 30);
            child.AddComponent<MergeBone>();

            // child bindpose intentionally differs from the current pose so transBindPose is not identity
            var offset = Matrix4x4.TRS(new Vector3(0.1f, 0.2f, 0.3f), Quaternion.Euler(0, 0, 45), Vector3.one * 1.5f);

            const int vertexCount = 3 * 1500;
            var positions = new Vector3[vertexCount];
            var boneWeights = new BoneWeight[vertexCount];
            var deltaVertices = new Vector3[vertexCount];
            var deltaNormals = new Vector3[vertexCount];
            var deltaTangents = new Vector3[vertexCount];
            var indices = new int[vertexCount];
            for (var i = 0; i < vertexCount; i++)
            {
                positions[i] = new Vector3(i % 16, i / 16 % 16, i / 256) * 0.01f;
                boneWeights[i] = (i % 3) switch
                {
                    0 => new BoneWeight { boneIndex0 = 1, weight0 = 1 },
                    1 => new BoneWeight { boneIndex0 = 0, weight0 = 0.5f, boneIndex1 = 1, weight1 = 0.5f },
                    _ => new BoneWeight { boneIndex0 = 0, weight0 = 1 },
                };
                deltaVertices[i] = new Vector3(1, 2, 3 + i * 0.001f);
                deltaNormals[i] = new Vector3(0, 1, 0);
                deltaTangents[i] = new Vector3(1, 0, 0);
                indices[i] = i;
            }

            var mesh = new Mesh
            {
                vertices = positions,
                boneWeights = boneWeights,
                bindposes = new UnityEngine.Matrix4x4[]
                {
                    parent.transform.worldToLocalMatrix,
                    child.transform.worldToLocalMatrix * offset,
                },
                subMeshCount = 2,
            };
            mesh.SetIndices(indices, MeshTopology.Triangles, 0);
            mesh.SetIndices(indices, MeshTopology.Triangles, 1);
            mesh.AddBlendShapeFrame("shape", 100, deltaVertices, deltaNormals, deltaTangents);

            var rendererObject = Utils.NewGameObject("Renderer", avatar.transform);
            var renderer = rendererObject.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.bones = new[] { parent.transform, child.transform };
            renderer.sharedMaterials = new Material[2];

            var context = new BuildContext(avatar, null);
            context.ActivateExtensionContext<MeshInfo2Context>();
            context.ActivateExtensionContext<ObjectMappingContext>();
            context.ActivateExtensionContext<DestroyTracker.ExtensionContext>();
            context.GetMappingBuilder()
                .ImportModifications(new AnimatorParser(true).GatherAnimationModifications(context));
            context.GetState<AAOEnabled>().Enabled = true;
            context.ActivateExtensionContext<GCComponentInfoContext>();

            // duplicate vertices of the second submesh like Merge Material does
            var meshInfo2 = context.GetMeshInfoFor(renderer);
            var secondSubMesh = meshInfo2.SubMeshes[1];
            for (var i = 0; i < secondSubMesh.Vertices.Count; i++)
            {
                var cloned = secondSubMesh.Vertices[i].Clone();
                meshInfo2.VerticesMutable.Add(cloned);
                secondSubMesh.Vertices[i] = cloned;
            }

            LogTestUtility.Test(_ => MergeBoneProcessor.RunPass(context));

            var failures = 0;
            var firstFailure = "";
            foreach (var vertex in meshInfo2.Vertices)
            {
                var buffer = vertex.BlendShapeBuffer;
                var index = vertex.BlendShapeBufferVertexIndex;
                var matrix = (index % 3) switch
                {
                    0 => offset,
                    1 => 0.5f * Matrix4x4.identity + 0.5f * offset,
                    _ => Matrix4x4.identity,
                };

                Check("vertex", buffer.DeltaVertices[0][index], matrix.MultiplyPoint3x3(deltaVertices[index]));
                Check("normal", buffer.DeltaNormals[0][index], matrix.MultiplyPoint3x3(deltaNormals[index]));
                Check("tangent", buffer.DeltaTangents[0][index], matrix.MultiplyPoint3x3(deltaTangents[index]));

                void Check(string kind, Vector3 actual, Vector3 expected)
                {
                    if ((actual - expected).magnitude < 1e-4f) return;
                    if (failures++ == 0)
                        firstFailure = $"{kind} delta of vertex {index}: expected {expected:F5} but was {actual:F5}";
                }
            }

            Assert.That(failures, Is.Zero, firstFailure);

            context.DeactivateAllExtensionContexts();
        }
    }
}
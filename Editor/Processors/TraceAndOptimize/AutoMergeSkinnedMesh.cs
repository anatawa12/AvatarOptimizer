using System;
using System.Collections.Generic;
using System.Linq;
using Anatawa12.AvatarOptimizer.API;
using Anatawa12.AvatarOptimizer.Processors.SkinnedMeshes;
using nadena.dev.ndmf;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;

namespace Anatawa12.AvatarOptimizer.Processors.TraceAndOptimizes
{
    internal class AutoMergeSkinnedMesh : TraceAndOptimizePass<AutoMergeSkinnedMesh>
    {
        public override string DisplayName => "T&O: AutoMergeSkinnedMesh";
        protected override bool Enabled(TraceAndOptimizeState state) => state.MergeSkinnedMesh;

        protected override void Execute(BuildContext context, TraceAndOptimizeState state)
        {
            var mergeMeshes = FilterMergeMeshes(context, state);
            if (mergeMeshes.Count == 0) return;

            CategoryMeshesForMerge(context, mergeMeshes, out var categorizedMeshes);
            
            Func<MeshInfo2[], (int[][], List<(MeshTopology, Material?)>)> createSubMeshes;

            // createSubMeshes must preserve first material to be the first material
            if (state.MergeMaterials)
                createSubMeshes = state.AllowShuffleMaterialSlots
                    ? CreateSubMeshesMergeShuffling
                    : CreateSubMeshesMergePreserveOrder;
            else
                createSubMeshes = CreateSubMeshesNoMerge;

            MergeMeshes(context, state, categorizedMeshes, createSubMeshes);
        }

        public static List<MeshInfo2> FilterMergeMeshes(BuildContext context, TraceAndOptimizeState state)
        {
            Profiler.BeginSample("Collect for Dependencies to not merge dependant objects");

            var componentInfos = context.Extension<GCComponentInfoContext>();

            var entryPointMap = DependantMap.CreateEntrypointsMap(context);

            // if MMD World Compatibility is enabled, body mesh will be animated by MMD World
            if (state.MmdWorldCompatibility)
            {
                var mmdBody = context.AvatarRootTransform.Find("Body");
                if (mmdBody != null)
                {
                    if (mmdBody.TryGetComponent<SkinnedMeshRenderer>(out var mmdBodyRenderer))
                    {
                        entryPointMap[componentInfos.GetInfo(mmdBodyRenderer)]
                            .TryAdd(context.AvatarRootTransform, GCComponentInfo.DependencyType.Normal);
                    }
                }
            }

            Profiler.EndSample();

            Profiler.BeginSample("Collect Merging Targets");
            var mergeMeshes = new List<MeshInfo2>();

            // first, filter Renderers
            foreach (var meshRenderer in context.GetComponents<SkinnedMeshRenderer>())
            {
                if (state.Exclusions.Contains(meshRenderer.gameObject)) continue;

                // if the renderer is referenced by other components, we can't merge it
                var componentInfo = componentInfos.TryGetInfo(meshRenderer);
                if (componentInfo != null)
                {
                    var dependants = entryPointMap[componentInfo].Keys.ToList();
                    if (dependants.Count != 1 || dependants[0] != meshRenderer)
                    {
                        continue;
                    }
                }

                var meshInfo = context.GetMeshInfoFor(meshRenderer);
                if (
                    // MakeBoned can break the mesh in extremely rare cases with complex shader gimmicks
                    // so we can't call in T&O
                    meshInfo.Bones.Count > 0
                    // FlattenMultiPassRendering will increase polygon count by VRChat so it's not good for T&O
                    && meshInfo.SubMeshes.All(x => x.SharedMaterials.Length == 1)
                    // Since 1.8.0 (targets 2022) we merge meshes with BlendShapes with RenameToAvoidConflict
                    // && meshInfo.BlendShapes.Count == 0
                    // Animating renderer is not supported by this optimization
                    && !IsAnimatedForbidden(context.GetAnimationComponent(meshRenderer))
                    // any other components are not supported
                    && !HasUnsupportedComponents(meshRenderer.gameObject)
                    // root bone must be defined
                    && meshInfo.RootBone != null
                    // light probe usage must be defined if reflection probe usage is defined
                    && (meshRenderer.lightProbeUsage == LightProbeUsage.Off
                        && meshRenderer.reflectionProbeUsage == ReflectionProbeUsage.Off
                        || meshRenderer.probeAnchor != null)
                    // light probe proxy volume override must be defined if light probe usage is UseProxyVolume
                    && (meshRenderer.lightProbeUsage != LightProbeUsage.UseProxyVolume
                        || meshRenderer.lightProbeProxyVolumeOverride != null)
                    // shader must not use vertex index.
                    // Even if the original mesh is already shuffled, we won't merge automatically because
                    // user may configure material to match with affected vertex index.
                    // Note for users reading this comment: Vertex Index after remove mesh or merge mesh is 
                    // not guaranteed so upgrading Avatar Optimizer may break your avatar if you rely on vertex index
                    // after Remove Mesh By **** or Merge Skinned Mesh.
                    && !context.GetAllPossibleMaterialFor(meshRenderer)
                        .Any(x => context.GetMaterialInformation(x)?.DefaultResult?.UseVertexIndex ?? false)

                    // other notes:
                    // - activeness animation can be ignored here because we'll combine based on activeness animation
                    // - normals existence can be ignored because we'll combine based on normals
                )
                {
                    mergeMeshes.Add(meshInfo);
                }
            }

            return mergeMeshes;
        }

        public static void CategoryMeshesForMerge(BuildContext context, List<MeshInfo2> mergeMeshes,
            out Dictionary<CategorizationKey, List<MeshInfo2>> categorizedMeshes)
        {
            List<MeshInfo2> orphanMeshes;
            // then, group by mesh attributes
            categorizedMeshes = new Dictionary<CategorizationKey, List<MeshInfo2>>();
            foreach (var meshInfo2 in mergeMeshes)
            {
                var activenessInfo = GetActivenessInformation(context, meshInfo2.SourceRenderer);
                if (activenessInfo == null)
                    continue; // animating activeness with non animator is not supported
                var (activeness, activenessAnimationLocations) = activenessInfo.Value;

                var rendererAnimationLocations =
                    GetAnimationLocationsForRendererAnimation(context, (SkinnedMeshRenderer)meshInfo2.SourceRenderer,
                        out var materialContactWriters);
                if (rendererAnimationLocations == null)
                    continue; // animating renderer properties with non animator is not supported

                var vrmFirstPersonFlag = GetVrmFirstPersonFlag(context, meshInfo2.SourceRenderer);

                var key = new CategorizationKey(meshInfo2, activeness, activenessAnimationLocations,
                    rendererAnimationLocations, materialContactWriters, vrmFirstPersonFlag);
                if (!categorizedMeshes.TryGetValue(key, out var list))
                {
                    list = new List<MeshInfo2>();
                    categorizedMeshes[key] = list;
                }

                list.Add(meshInfo2);
            }

            orphanMeshes = new List<MeshInfo2>();

            // remove single mesh group
            foreach (var (key, list) in categorizedMeshes.ToArray())
            {
                if (list.Count == 1)
                {
                    categorizedMeshes.Remove(key);
                    orphanMeshes.Add(list[0]);
                }
            }

            Profiler.EndSample();
        }

        public static void MergeMeshes(BuildContext context, TraceAndOptimizeState state,
            Dictionary<CategorizationKey, List<MeshInfo2>> categorizedMeshes,
            Func<MeshInfo2[], (int[][], List<(MeshTopology, Material?)>)> createSubMeshes)
        {
            Profiler.BeginSample("Merge Meshes");

            var index = 0;
            Func<bool, GameObject> gameObjectFactory = (intermediate) => new GameObject(intermediate ? $"$$AAO_AUTO_MERGE_SMR_INTERMEDIATE_{index++}" : $"$$AAO_AUTO_MERGE_SKINNED_MESH_{index++}");

            var mappingBuilder = context.GetMappingBuilder();

            foreach (var (key, meshInfosBeforeAnimator) in categorizedMeshes)
            foreach (var (meshInfos, animatorRoot) in CategorizeByAnimatorRoots(context, meshInfosBeforeAnimator))
            {
                if (!state.MergeMaterialAnimatingSkinnedMesh &&
                    (key.RendererAnimationLocations.Count != 0 || key.MaterialContactWriters.Count != 0))
                    continue;

                if (key.Activeness != Activeness.Animating)
                {
                    if (state.MergeStaticSkinnedMesh)
                    {
                        MergeStaticSkinnedMesh(context, gameObjectFactory, key, meshInfos, animatorRoot, createSubMeshes);
                    }
                }
                else
                {
                    if (state.MergeAnimatingSkinnedMesh)
                    {
                        MergeAnimatingSkinnedMesh(context, gameObjectFactory, key, meshInfos, animatorRoot, createSubMeshes,
                            mappingBuilder);
                    }
                }
            }

            Profiler.EndSample();
        }

        // We need to keep the Skinned Mesh Renderer under Animator GameObject
        private static List<(List<MeshInfo2>, Transform animator)> CategorizeByAnimatorRoots(
            BuildContext context, List<MeshInfo2> meshes)
        {
            if (meshes.Count <= 1) return new() { (meshes, context.AvatarRootTransform) };
            var byAnimator = new Dictionary<Transform, List<MeshInfo2>>();
            var innermostNodes = new List<Transform?>();

            foreach (var meshInfo2 in meshes)
            {
                var component = context.GetAnimationComponent(meshInfo2.SourceRenderer);
                var changes = component.GetAllPropertyInfo
                    .Where(x => x.name != Props.EnabledFor(meshInfo2.SourceRenderer))
                    .SelectMany(x =>
                        (x.info.FloatNodeOpt?.SourceComponents.Where(x => x is Animator or Animation)
                            .Select(x => x.transform) ?? Array.Empty<Transform>())
                        .Concat(x.info.ObjectNodeOpt?.SourceComponents.Where(x => x is Animator or Animation)
                            .Select(x => x.transform) ?? Array.Empty<Transform>()))
                    .ToHashSet();
                var innermost = changes.FirstOrDefault(c =>
                                    changes.All(x => x == c || c.transform.IsChildOf(x.transform)))
                                ?? context.AvatarRootTransform!;

                if (!byAnimator.TryGetValue(innermost, out var list))
                    byAnimator.Add(innermost, list = new List<MeshInfo2>());

                list.Add(meshInfo2);

                if (!innermostNodes.Any(e => e!.transform.IsChildOf(innermost.transform)))
                {
                    // Remove parents of current innermost, and add current instead.
                    innermostNodes.RemoveAll(x => innermost.transform.IsChildOf(x!.transform));
                    innermostNodes.Add(innermost);
                }
            }

            var result = new List<(List<MeshInfo2>, Transform)>();

            while (innermostNodes.Any(x => x != null))
            {
                var (index, rendererPairs) = innermostNodes.Select((transform, index) =>
                {
                    var renderers = transform == null ? new List<KeyValuePair<Transform, List<MeshInfo2>>>() : byAnimator.Where(x => x.Key == transform || transform.IsChildOf(x.Key)).ToList();
                    return (index, renderers);
                }).MaxBy(x => x.renderers.Sum(y => y.Value.Count));

                foreach (var keyValuePair in rendererPairs)
                    byAnimator.Remove(keyValuePair.Key);

                var renderers = rendererPairs.SelectMany(x => x.Value).ToList();

                if (renderers.Count <= 1) break;

                result.Add((renderers, innermostNodes[index]!));
                innermostNodes[index] = null;
            }

            return result;
        }

        private static void MergeStaticSkinnedMesh(
            BuildContext context,
            Func<bool, GameObject> gameObjectFactory,
            CategorizationKey key,
            List<MeshInfo2> meshInfos,
            Transform animatorRoot,
            Func<MeshInfo2[], (int[][], List<(MeshTopology, Material?)>)> createSubMeshes
        )
        {
            Tracing.Trace(TracingArea.TraceAndOptimizeDecision, $"Merging non-toggled skinned meshes: {string.Join(", ", meshInfos.Select(x => x.SourceRenderer != null ? x.SourceRenderer.name : "unknown renderer"))} into one.");
            // if there's no activeness animation, we merge them at animator root
            var newSkinnedMeshRenderer = CreateNewRenderer(gameObjectFactory, animatorRoot, key);
            newSkinnedMeshRenderer.gameObject.SetActive(key.Activeness == Activeness.AlwaysActive);
            newSkinnedMeshRenderer.gameObject.layer = GetMostCommonLayer(meshInfos);
            var newMeshInfo = context.GetMeshInfoFor(newSkinnedMeshRenderer);
            var meshInfosArray = meshInfos.ToArray();

            var gcContext = context.Extension<GCComponentInfoContext>();
            gcContext.NewComponent(newSkinnedMeshRenderer.transform);
            gcContext.NewComponent(newSkinnedMeshRenderer);

            var (subMeshIndexMap, materials) = createSubMeshes(meshInfosArray);

            MergeSkinnedMeshProcessor.DoMerge(context, newMeshInfo, meshInfosArray, subMeshIndexMap, materials);

            // We process FindUnusedObjects after this pass so we wipe empty renderer object in that pass
            MergeSkinnedMeshProcessor.RemoveOldRenderers(newMeshInfo, meshInfosArray,
                removeEmptyRendererObject: false);

            APIInternal.SkinnedMeshRendererInformation.AddDependencyInformation(gcContext.GetInfo(newSkinnedMeshRenderer), newMeshInfo);
        }

        private static void MergeAnimatingSkinnedMesh(
            BuildContext context,
            Func<bool, GameObject> gameObjectFactory,
            CategorizationKey key,
            List<MeshInfo2> meshInfos,
            Transform animatorRoot,
            Func<MeshInfo2[], (int[][], List<(MeshTopology, Material?)>)> createSubMeshes,
            ObjectMappingBuilder<PropertyInfo> mappingBuilder)
        {
            Tracing.Trace(TracingArea.TraceAndOptimizeDecision, $"Merging non-toggled skinned meshes: {string.Join(", ", meshInfos.Select(x => x.SourceRenderer != null ? x.SourceRenderer.name : "unknown renderer"))} into one.");
            // if there is activeness animation, we have to decide the parent of merged mesh

            var commonParent = ComputeCommonParent(meshInfos, context.AvatarRootTransform);

            // We need to ensure the renderer is under animator root.
            if (!commonParent.IsChildOf(animatorRoot)) commonParent = animatorRoot;

            var activenessAnimatingProperties =
                GetActivenessAnimationPropertiesNotAffectsCommonParent(context, meshInfos[0], commonParent);

            // we have to have intermediate GameObject to simulate activeness animation 
            commonParent = CreateIntermediateGameObjects(context, activenessAnimatingProperties, gameObjectFactory,
                commonParent, keepPropertyCount: 2);

            var newSkinnedMeshRenderer = CreateNewRenderer(gameObjectFactory, commonParent, key);
            newSkinnedMeshRenderer.gameObject.layer = GetMostCommonLayer(meshInfos);

            var gcContext = context.Extension<GCComponentInfoContext>();
            gcContext.NewComponent(newSkinnedMeshRenderer.transform);
            gcContext.NewComponent(newSkinnedMeshRenderer);

            // process rest activeness animation
            if (activenessAnimatingProperties.Count > 0)
            {
                var (initial, sourceComponent, property) = activenessAnimatingProperties.RemoveLast();

                mappingBuilder.RecordCopyProperty(
                    sourceComponent, property,
                    newSkinnedMeshRenderer.gameObject, Props.IsActive);
                newSkinnedMeshRenderer.gameObject.SetActive(initial);
            }

            if (activenessAnimatingProperties.Count > 0)
            {
                var (initial, sourceComponent, property) = activenessAnimatingProperties.RemoveLast();

                mappingBuilder.RecordCopyProperty(
                    sourceComponent, property,
                    newSkinnedMeshRenderer, Props.EnabledFor(newSkinnedMeshRenderer));
                newSkinnedMeshRenderer.enabled = initial;
            }

            Utils.Assert(activenessAnimatingProperties.Count == 0);

            var newMeshInfo = context.GetMeshInfoFor(newSkinnedMeshRenderer);
            var meshInfosArray = meshInfos.ToArray();

            var (subMeshIndexMap, materials) = createSubMeshes(meshInfosArray);

            MergeSkinnedMeshProcessor.DoMerge(context, newMeshInfo, meshInfosArray, subMeshIndexMap, materials);

            // We process FindUnusedObjects after this pass so we wipe empty renderer object in that pass
            MergeSkinnedMeshProcessor.RemoveOldRenderers(newMeshInfo, meshInfosArray,
                removeEmptyRendererObject: false);
            
            APIInternal.SkinnedMeshRendererInformation.AddDependencyInformation(gcContext.GetInfo(newSkinnedMeshRenderer), newMeshInfo);
        }

        private static Transform ComputeCommonParent(IReadOnlyList<MeshInfo2> meshInfos, Transform avatarRoot)
        {
            // if there is activeness animation, we have to decide the parent of merged mesh
            var commonParents = new HashSet<Transform>(
                meshInfos[0].SourceRenderer.transform.ParentEnumerable(root: avatarRoot));
            foreach (var meshInfo in meshInfos.Skip(1))
                commonParents.IntersectWith(
                    meshInfo.SourceRenderer.transform.ParentEnumerable(root: avatarRoot));

            Transform? commonParent = null;
            // we merge at the child-most common parent
            foreach (var someCommonParent in commonParents)
            {
                if (someCommonParent.DirectChildrenEnumerable().All(c => !commonParents.Contains(c)))
                {
                    commonParent = someCommonParent;
                    break;
                }
            }

            // if there's no common parent, we merge them at root
            if (commonParent == null)
                commonParent = avatarRoot;

            return commonParent;
        }

        private static List<(bool, ComponentOrGameObject, string)>
            GetActivenessAnimationPropertiesNotAffectsCommonParent(
                BuildContext context, MeshInfo2 meshInfo, Transform commonParent)
        {
            var properties = new List<(bool, ComponentOrGameObject, string)>();

            {
                if (context.GetAnimationComponent(meshInfo.SourceRenderer).IsAnimatedFloat(Props.EnabledFor(meshInfo.SourceRenderer)))
                {
                    properties.Add((meshInfo.SourceRenderer.enabled, meshInfo.SourceRenderer, Props.EnabledFor(meshInfo.SourceRenderer)));
                }
            }
            foreach (var transform in
                     meshInfo.SourceRenderer.transform.ParentEnumerable(commonParent, includeMe: true))
            {
                var gameObject = transform.gameObject;
                if (context.GetAnimationComponent(gameObject).IsAnimatedFloat(Props.IsActive))
                {
                    properties.Add((gameObject.activeSelf, gameObject, Props.IsActive));
                }
            }

            return properties;
        }

        private static Transform CreateIntermediateGameObjects(
            BuildContext context,
            IList<(bool, ComponentOrGameObject, string)> activenessAnimatingProperties,
            Func<bool, GameObject> gameObjectFactory,
            Transform commonParent,
            int keepPropertyCount)
        {
            while (activenessAnimatingProperties.Count > keepPropertyCount)
            {
                var newIntermediateGameObject = gameObjectFactory(true);
                newIntermediateGameObject.transform.SetParent(commonParent);
                newIntermediateGameObject.transform.localPosition = Vector3.zero;
                newIntermediateGameObject.transform.localRotation = Quaternion.identity;
                newIntermediateGameObject.transform.localScale = Vector3.one;

                context.Extension<GCComponentInfoContext>().NewComponent(newIntermediateGameObject.transform);
                var (initial, sourceComponent, property) = activenessAnimatingProperties.RemoveLast();
                context.GetMappingBuilder().RecordCopyProperty(
                    sourceComponent, property,
                    newIntermediateGameObject, Props.IsActive);
                newIntermediateGameObject.SetActive(initial);

                commonParent = newIntermediateGameObject.transform;
            }

            return commonParent;
        }

        private static (Activeness, EqualsHashSet<(bool initial, EqualsHashSet<AnimationLocation> animations)>)?
            GetActivenessInformation(BuildContext context, Renderer component)
        {
            var alwaysInactive = false;
            var locations = new HashSet<(bool initial, EqualsHashSet<AnimationLocation> animations)>();
            {
                var p = context.GetAnimationComponent(component).GetFloatNode(Props.EnabledFor(component));
                if (p.ApplyState != AnimatorParsersV2.ApplyState.Never)
                {
                    if (p.ComponentNodes.Any(x => x is not AnimatorParsersV2.AnimatorPropModNode<AnimatorParsersV2.FloatValueInfo>))
                        return null;
                    locations.Add((component.enabled,
                        new EqualsHashSet<AnimationLocation>(AnimationLocation.CollectAnimationLocation(p))));
                }
                else
                {
                    alwaysInactive |= !component.enabled;
                }
            }
            foreach (var transform in
                     component.transform.ParentEnumerable(context.AvatarRootTransform, includeMe: true))
            {
                var p = context.GetAnimationComponent(transform.gameObject).GetFloatNode(Props.IsActive);
                if (p.ApplyState != AnimatorParsersV2.ApplyState.Never)
                {
                    if (p.ComponentNodes.Any(x => x is not AnimatorParsersV2.AnimatorPropModNode<AnimatorParsersV2.FloatValueInfo>))
                        return null;
                    locations.Add((transform.gameObject.activeSelf,
                        new EqualsHashSet<AnimationLocation>(AnimationLocation.CollectAnimationLocation(p))));
                }
                else
                {
                    alwaysInactive |= !transform.gameObject.activeSelf;
                }
            }

            Activeness activeness;
            if (alwaysInactive)
                activeness = Activeness.AlwaysInactive;
            else if (locations.Count == 0)
                activeness = Activeness.AlwaysActive;
            else
                activeness = Activeness.Animating;

            return (activeness,
                new EqualsHashSet<(bool initial, EqualsHashSet<AnimationLocation> animations)>(locations));
        }


        // defaultValue will be null if the animation is always applied. this means default value does not matter
        private static EqualsHashSet<(string property, float? defaultValue, EqualsHashSet<AnimationLocation> locations)>?
            GetAnimationLocationsForRendererAnimation(
                BuildContext context, SkinnedMeshRenderer component,
                out EqualsHashSet<(string property, Component writer)> materialContactWriters)
        {
            materialContactWriters = EqualsHashSet<(string, Component)>.Empty;
            HashSet<(string, Component)>? writers = null;
            var locations = new HashSet<(string property, float? defaultValue, EqualsHashSet<AnimationLocation> location)>();
            var animationComponent = context.GetAnimationComponent(component);

            foreach (var (property, node) in animationComponent.GetAllFloatProperties())
            {
                if (property == Props.EnabledFor(typeof(SkinnedMeshRenderer))) continue; // m_Enabled is proceed separatedly
                if (!node.ComponentNodes.Any()) continue; // skip empty nodes, likely means PPtr animation
                if (property.StartsWith("blendShape.", StringComparison.Ordinal)) continue; // blendShapes are renamed so we don't need to collect animation location
#if AAO_VRCSDK3_AVATARS_MATERIAL_CONTACTS_AND_ADVANCED_PROXIMITY
                // A receiver writes the same arrays to every target. Equal property names alone are not
                // sufficient: two different receivers can publish different data under the same name.
                if (node.ComponentNodes.First() is AnimatorParsersV2.VariableComponentPropModNode
                        { Component: VRC.Dynamics.ContactReceiver receiver } &&
                    (property == $"material.{receiver.ShaderPropertyNameTransforms}" ||
                     property == $"material.{receiver.ShaderPropertyNameData}") &&
                    node.ComponentNodes.All(x => x is AnimatorParsersV2.VariableComponentPropModNode &&
                                                 x.Component == receiver))
                {
                    (writers ??= new HashSet<(string, Component)>()).Add((property, receiver));
                    continue;
                }
#endif
                if (node.ComponentNodes.Any(x => x is not AnimatorParsersV2.AnimatorPropModNode<AnimatorParsersV2.FloatValueInfo>))
                    return null;

                float? defaultValue;
                if (node.ApplyState == AnimatorParsersV2.ApplyState.Always)
                {
                    defaultValue = null;
                }
                else
                {
                    if (GetDefaultValue(property, context, component) is not { } value)
                        return null;
                    defaultValue = value;
                }

                locations.Add((property, defaultValue,
                    new EqualsHashSet<AnimationLocation>(AnimationLocation.CollectAnimationLocation(node))));
            }

            if (writers != null) materialContactWriters = new EqualsHashSet<(string, Component)>(writers);
            return new EqualsHashSet<(string property, float? defaultValue, EqualsHashSet<AnimationLocation> location)>(locations);
        }

        private static VrmFirstPersonFlag GetVrmFirstPersonFlag(BuildContext context, Component component)
        {
            // note: unset will fallback to Auto
            return context.GetMappingBuilder().GetVrmFirstPersonFlag(component) ?? VrmFirstPersonFlag.Auto;
        }
        private static int GetMostCommonLayer(List<MeshInfo2> meshInfos)
        {
            var layerCounts = new Dictionary<int, int>();

            foreach (var meshInfo in meshInfos)
            {
                var layer = meshInfo.SourceRenderer.gameObject.layer;
                layerCounts.TryGetValue(layer, out var count);
                layerCounts[layer] = count + 1;
            }

            // note: If multiple layers have the same count, use the lowest layer number.
            return layerCounts
                .OrderByDescending(x => x.Value)
                .ThenBy(x => x.Key)
                .First()
                .Key;
        }

        private static SkinnedMeshRenderer CreateNewRenderer(
            Func<bool, GameObject> gameObjectFactory,
            Transform parent,
            CategorizationKey key
        )
        {
            var newRenderer = gameObjectFactory(false);
            newRenderer.transform.SetParent(parent);
            newRenderer.transform.localPosition = Vector3.zero;
            newRenderer.transform.localRotation = Quaternion.identity;
            newRenderer.transform.localScale = Vector3.one;

            var newSkinnedMeshRenderer = newRenderer.AddComponent<SkinnedMeshRenderer>();
            newSkinnedMeshRenderer.localBounds = key.Bounds;
            newSkinnedMeshRenderer.shadowCastingMode = key.ShadowCastingMode;
            newSkinnedMeshRenderer.receiveShadows = key.ReceiveShadows;
            newSkinnedMeshRenderer.lightProbeUsage = key.LightProbeUsage;
            newSkinnedMeshRenderer.reflectionProbeUsage = key.ReflectionProbeUsage;
#pragma warning disable CS0618 // Type or member is obsolete // Unity 6000.7 deprecates Renderer.allowOcclusionWhenDynamic
            newSkinnedMeshRenderer.allowOcclusionWhenDynamic = key.AllowOcclusionWhenDynamic;
#pragma warning restore CS0618 // Type or member is obsolete
            newSkinnedMeshRenderer.lightProbeProxyVolumeOverride = key.LightProbeProxyVolumeOverride;
            newSkinnedMeshRenderer.probeAnchor = key.ProbeAnchor;
            newSkinnedMeshRenderer.quality = key.Quality;
            newSkinnedMeshRenderer.updateWhenOffscreen = key.UpdateWhenOffscreen;
            newSkinnedMeshRenderer.rootBone = key.RootBone;
            newSkinnedMeshRenderer.skinnedMotionVectors = key.SkinnedMotionVectors;

            return newSkinnedMeshRenderer;
        }

        // must preserve first material to be the first material
        public static (int[][], List<(MeshTopology, Material?)>) CreateSubMeshesNoMerge(MeshInfo2[] meshInfos)
        {
            var subMeshIndexMap = new int[meshInfos.Length][];
            var materials = new List<(MeshTopology topology, Material? material)>();
            for (var i = 0; i < meshInfos.Length; i++)
            {
                var meshInfo = meshInfos[i];
                var indices = subMeshIndexMap[i] = new int[meshInfo.SubMeshes.Count];
                for (var j = 0; j < meshInfo.SubMeshes.Count; j++)
                {
                    indices[j] = materials.Count;
                    materials.Add(
                        (meshInfo.SubMeshes[j].Topology, meshInfo.SubMeshes[j].SharedMaterials[0]));
                }
            }

            return (subMeshIndexMap, materials);
        }

        public static (int[][], List<(MeshTopology, Material?)>) CreateSubMeshesMergeShuffling(MeshInfo2[] meshInfos) =>
            MergeSkinnedMeshProcessor.GenerateSubMeshMapping(meshInfos, new HashSet<Material>());

        // must preserve first material to be the first material
        public static (int[][], List<(MeshTopology, Material?)>) CreateSubMeshesMergePreserveOrder(MeshInfo2[] meshInfos)
        {
            // merge consecutive submeshes with same material to one for simpler logic
            // note: both start and end are inclusive
            var reducedMeshInfos =
                new LinkedList<((MeshTopology topology, Material? material) info, (int start, int end) actualIndices)>
                    [meshInfos.Length];

            for (var meshI = 0; meshI < meshInfos.Length; meshI++)
            {
                var meshInfo = meshInfos[meshI];
                var reducedMeshInfo =
                    new LinkedList<((MeshTopology topology, Material? material) info, (int start, int end) actualIndices
                        )>();

                if (meshInfo.SubMeshes.Count > 0)
                {
                    reducedMeshInfo.AddLast(((meshInfo.SubMeshes[0].Topology, meshInfo.SubMeshes[0].SharedMaterial),
                        (0, 0)));

                    for (var subMeshI = 1; subMeshI < meshInfo.SubMeshes.Count; subMeshI++)
                    {
                        var info = (meshInfo.SubMeshes[subMeshI].Topology, meshInfo.SubMeshes[subMeshI].SharedMaterial);
                        var last = reducedMeshInfo.Last!.Value;
                        if (last.info.Equals(info))
                        {
                            last.actualIndices.end = subMeshI;
                            reducedMeshInfo.Last.Value = last;
                        }
                        else
                        {
                            reducedMeshInfo.AddLast((info, (subMeshI, subMeshI)));
                        }
                    }
                }

                reducedMeshInfos[meshI] = reducedMeshInfo;
            }

            var subMeshIndexMap = new int[reducedMeshInfos.Length][];
            for (var i = 0; i < meshInfos.Length; i++)
                subMeshIndexMap[i] = new int[meshInfos[i].SubMeshes.Count];

            var materials = new List<(MeshTopology topology, Material? material)>();


            while (reducedMeshInfos.Any(x => x.First != null))
            {
                var meshIndex = GetNextAddingMeshIndex();

                var meshInfo = reducedMeshInfos[meshIndex];
                var currentNode = meshInfo.First!;

                var destMaterialIndex = materials.Count;
                materials.Add(currentNode.Value.info);

                for (var index = 0; index < reducedMeshInfos.Length; index++)
                {
                    var reducedMeshInfo = reducedMeshInfos[index];
                    if (reducedMeshInfo.First != null && reducedMeshInfo.First.Value.info == currentNode.Value.info)
                    {
                        var actualIndex = reducedMeshInfo.First.Value.actualIndices;
                        for (var subMeshI = actualIndex.start; subMeshI <= actualIndex.end; subMeshI++)
                            subMeshIndexMap[index][subMeshI] = destMaterialIndex;

                        reducedMeshInfo.RemoveFirst();
                    }
                }
            }

            return (subMeshIndexMap, materials);

            int GetNextAddingMeshIndex()
            {
                // first, try to find the first material that is not used by other (non-first)
                for (var meshIndex = 0; meshIndex < reducedMeshInfos.Length; meshIndex++)
                {
                    var meshInfo = reducedMeshInfos[meshIndex];
                    var currentNode = meshInfo.First;
                    if (currentNode == null) continue;

                    if (!UsedByRest(currentNode.Value.info))
                    {
                        return meshIndex;
                    }
                }

                // then, find most-used material
                var mostUsedMaterial = reducedMeshInfos
                    .Select((value, meshIndex) => (value, meshIndex))
                    .Where(x => x.value.First != null)
                    .GroupBy(x => x.value.First!.Value.info)
                    .OrderByDescending(x => x.Count())
                    .First()
                    .First()
                    .meshIndex;

                return mostUsedMaterial;
            }

            bool UsedByRest((MeshTopology topology, Material? material) subMesh)
            {
                foreach (var meshInfo in reducedMeshInfos)
                {
                    var currentNode = meshInfo.First;
                    if (currentNode == null) continue;

                    if (currentNode.Value.info == subMesh)
                        currentNode = currentNode.Next; // skip same material at first

                    if (currentNode == null) continue;

                    // returns true if the material is used by other subMesh
                    while (currentNode != null)
                    {
                        if (currentNode.Value.info == subMesh)
                            return true;
                        currentNode = currentNode.Next;
                    }
                }

                return false;
            }
        }

        private static bool IsAnimatedForbidden(AnimationComponentInfo<PropertyInfo> component)
        {
            // any of object / pptr / material animation is forbidden
            if (component.GetAllObjectProperties().Any(x => x.node.ComponentNodes.Any()))
                return true;

            foreach (var (name, node) in component.GetAllFloatProperties())
            {
                // skip non animating ones
                if (!node.ComponentNodes.Any()) continue;
                // m_Enabled is allowed
                if (name == Props.EnabledFor(typeof(SkinnedMeshRenderer))) continue;

                // Note: when you added some other allowed properties,
                // You have to add default value handling in GetDefaultValue below

                // blendShapes are renamed to avoid conflict, so it's allowed
                if (name.StartsWith("blendShape.", StringComparison.Ordinal)) continue;
                // material properties are allowed, will be merged if animated similarly
                if (name.StartsWith("material.", StringComparison.Ordinal)) continue;
                // other float properties are forbidden
                return true;
            }

            return false;
        }

        private static float? GetDefaultValue(string property, BuildContext context, SkinnedMeshRenderer component)
        {
            var meshInfo = context.GetMeshInfoFor(component);
            if (property.StartsWith("material.", StringComparison.Ordinal))
            {
                var materialProperty = property.Substring("material.".Length);
                var material = meshInfo
                    .SubMeshes.FirstOrDefault()
                    ?.SharedMaterials?.FirstOrDefault();

                // according to experiment, if the material is not set, the value becomes 0
                if (material == null) return 0;

                if (materialProperty.Length > 3 && materialProperty[^2] == '.')
                {
                    // xyzw or rgba
                    var propertyName = materialProperty[..^2];
                    var channel = materialProperty[^1];

                    return channel switch
                    {
                        'x' => material.SafeGetVector(propertyName).x,
                        'y' => material.SafeGetVector(propertyName).y,
                        'z' => material.SafeGetVector(propertyName).z,
                        'w' => material.SafeGetVector(propertyName).w,
                        'r' => material.SafeGetColor(propertyName).r,
                        'g' => material.SafeGetColor(propertyName).g,
                        'b' => material.SafeGetColor(propertyName).b,
                        'a' => material.SafeGetColor(propertyName).a,
                        _ => null
                    };
                }
                else
                {
                    // float
                    return material.SafeGetFloat(materialProperty);
                }
            }

            throw new InvalidOperationException($"AAO forgot to implement handling for {property}");
        }

        private static bool HasUnsupportedComponents(GameObject gameObject)
        {
            return !gameObject.GetComponents<Component>().All(component =>
                component is Transform
                || component is SkinnedMeshRenderer
                || component is AvatarTagComponent
                || component is Animator);
        }

        internal enum Activeness
        {
            AlwaysActive,
            AlwaysInactive,
            Animating,
        }

        // Here's the all list of properties in SkinnedMeshRenderer
        // Renderer:
        // - bounds (local bounds) - must be same
        // - enabled - must be same
        // - shadowCastingMode - must be same
        // - receiveShadows - must be same
        // - forceRenderingOff - skip: not saved
        // - staticShadowCaster - no meaning for Built-in Render Pipeline
        // - motionVectorGenerationMode - no meaning for Skinned Mesh Renderer
        // - lightProbeUsage - must be same
        // - reflectionProbeUsage - must be same
        // - renderingLayerMask - no meaning for Built-in Render Pipeline
        // - rendererPriority - no meaning for Built-in Render Pipeline
        // - rayTracingMode - no meaning for Built-in Render Pipeline
        // - sortingLayerName - no meaning for Skinned Mesh Renderer
        // - sortingOrder - no meaning for Skinned Mesh Renderer
        // - allowOcclusionWhenDynamic - must be same
        // - lightProbeProxyVolumeOverride - must be same, null if lightProbeUsage is not ProxyVolume
        // - probeAnchor - must be same, null if lightProbeUsage and reflectionProbeUsage are off
        // - lightmapIndex - no meaning for Skinned Mesh Renderer
        // - realtimeLightmapIndex - no meaning for Skinned Mesh Renderer
        // - lightmapScaleOffset - no meaning for Skinned Mesh Renderer
        // - realtimeLightmapScaleOffset - no meaning for Skinned Mesh Renderer
        // - (shared)materials - merge
        // SkinnedMeshRenderer:
        // - quality - must be same
        // - updateWhenOffscreen - must be same
        // - forceMatrixRecalculationPerRender - skip: not saved
        // - rootBone - must be same
        // - bones - merge
        // - sharedMesh - merge
        // - skinnedMotionVectors - must be same
        // - blendShapes - always empty
        internal struct CategorizationKey : IEquatable<CategorizationKey>
        {
            public bool HasNormals;

            public EqualsHashSet<(bool initial, EqualsHashSet<AnimationLocation> animation)>
                ActivenessAnimationLocations;

            // defaultValue will be null if the animation is always applied. this means default value does not matter
            public EqualsHashSet<(string property, float? defaultValue, EqualsHashSet<AnimationLocation> locations)>
                RendererAnimationLocations;
            public EqualsHashSet<(string property, Component writer)> MaterialContactWriters;
            public Activeness Activeness;
            public VrmFirstPersonFlag VrmFirstPersonFlag;

            // renderer properties
            public Bounds Bounds;
            public ShadowCastingMode ShadowCastingMode;
            public bool ReceiveShadows;
            public LightProbeUsage LightProbeUsage;
            public ReflectionProbeUsage ReflectionProbeUsage;
            public bool AllowOcclusionWhenDynamic;
            public GameObject LightProbeProxyVolumeOverride;
            public Transform ProbeAnchor;

            // skinned mesh renderer properties
            public SkinQuality Quality;
            public bool UpdateWhenOffscreen;
            public Transform RootBone;
            public bool SkinnedMotionVectors;

            public CategorizationKey(
                MeshInfo2 meshInfo2,
                Activeness activeness,
                EqualsHashSet<(bool initial, EqualsHashSet<AnimationLocation> animation)> activenessAnimationLocations,
                EqualsHashSet<(string property, float? defaultValue, EqualsHashSet<AnimationLocation> locations)>
                    rendererAnimationLocations,
                EqualsHashSet<(string property, Component writer)> materialContactWriters,
                VrmFirstPersonFlag vrmFirstPersonFlag
            )
            {
                var renderer = (SkinnedMeshRenderer)meshInfo2.SourceRenderer;

                HasNormals = meshInfo2.HasNormals;
                ActivenessAnimationLocations = activenessAnimationLocations;
                RendererAnimationLocations = rendererAnimationLocations;
                MaterialContactWriters = materialContactWriters;
                Activeness = activeness;
                VrmFirstPersonFlag = vrmFirstPersonFlag;

                Bounds = RoundError.Bounds(meshInfo2.Bounds);
                ShadowCastingMode = renderer.shadowCastingMode;
                ReceiveShadows = renderer.receiveShadows;
                LightProbeUsage = renderer.lightProbeUsage;
                ReflectionProbeUsage = renderer.reflectionProbeUsage;
#pragma warning disable CS0618 // Type or member is obsolete // Unity 6000.7 deprecates Renderer.allowOcclusionWhenDynamic
                AllowOcclusionWhenDynamic = renderer.allowOcclusionWhenDynamic;
#pragma warning restore CS0618 // Type or member is obsolete
                LightProbeProxyVolumeOverride = renderer.lightProbeProxyVolumeOverride;
                ProbeAnchor = renderer.probeAnchor;

                Quality = renderer.quality;
                UpdateWhenOffscreen = renderer.updateWhenOffscreen;
                RootBone = renderer.rootBone;
                SkinnedMotionVectors = renderer.skinnedMotionVectors;
            }

            public bool Equals(CategorizationKey other)
            {
                return HasNormals == other.HasNormals &&
                       ActivenessAnimationLocations.Equals(other.ActivenessAnimationLocations) &&
                       RendererAnimationLocations.Equals(other.RendererAnimationLocations) &&
                       MaterialContactWriters.Equals(other.MaterialContactWriters) &&
                       Activeness == other.Activeness &&
                       VrmFirstPersonFlag == other.VrmFirstPersonFlag &&
                       Bounds.Equals(other.Bounds) &&
                       ShadowCastingMode == other.ShadowCastingMode &&
                       ReceiveShadows == other.ReceiveShadows &&
                       LightProbeUsage == other.LightProbeUsage &&
                       ReflectionProbeUsage == other.ReflectionProbeUsage &&
                       AllowOcclusionWhenDynamic == other.AllowOcclusionWhenDynamic &&
                       Equals(LightProbeProxyVolumeOverride, other.LightProbeProxyVolumeOverride) &&
                       Equals(ProbeAnchor, other.ProbeAnchor) &&
                       Quality == other.Quality &&
                       UpdateWhenOffscreen == other.UpdateWhenOffscreen &&
                       Equals(RootBone, other.RootBone) &&
                       SkinnedMotionVectors == other.SkinnedMotionVectors;
            }

            public override bool Equals(object? obj)
            {
                return obj is CategorizationKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                var hashCode = new HashCode();
                hashCode.Add(HasNormals);
                hashCode.Add(ActivenessAnimationLocations);
                hashCode.Add(RendererAnimationLocations);
                hashCode.Add(MaterialContactWriters);
                hashCode.Add(Activeness);
                hashCode.Add(VrmFirstPersonFlag);
                hashCode.Add(Bounds);
                hashCode.Add(ShadowCastingMode);
                hashCode.Add(ReceiveShadows);
                hashCode.Add(LightProbeUsage);
                hashCode.Add(ReflectionProbeUsage);
                hashCode.Add(AllowOcclusionWhenDynamic);
                hashCode.Add(LightProbeProxyVolumeOverride);
                hashCode.Add(ProbeAnchor);
                hashCode.Add(Quality);
                hashCode.Add(UpdateWhenOffscreen);
                hashCode.Add(RootBone);
                hashCode.Add(SkinnedMotionVectors);
                return hashCode.ToHashCode();
            }
        }
    }
}

using Anatawa12.AvatarOptimizer.Processors;
using nadena.dev.ndmf;
using UnityEngine;
#if AAO_VRCSDK3_AVATARS
using System.Linq;
using VRC.Dynamics;
#endif

namespace Anatawa12.AvatarOptimizer
{
    internal static class ComponentValidation
    {
        public static void ValidateAll(GameObject root)
        {
            var tagComponents = root.GetComponentsInChildren<AvatarTagComponent>(true);
#if AAO_VRCSDK3_AVATARS
            // Explicit endpoint replacement is evaluated after merging. A marker on a source
            // must not silently be interpreted as an instruction to modify the entire merged PhysBone.
            var mergedSourceObjects = tagComponents.OfType<MergePhysBone>()
                .SelectMany(merge => merge.componentsSet.GetAsList()
                    .Where(source => source && source.gameObject != merge.gameObject))
                .Select(source => source.gameObject)
                .ToHashSet();
#endif
            foreach (var component in tagComponents)
            {
                switch (component)
                {
#if AAO_VRCSDK3_AVATARS
                    case ReplaceEndBoneWithEndpointPosition replacer:
                    {
                        using (ErrorReport.WithContextObject(replacer))
                        {
                            if (!replacer.GetComponent<VRCPhysBoneBase>() && !replacer.GetComponent<MergePhysBone>())
                                BuildLog.LogWarning("ReplaceEndBoneWithEndpointPosition:validation:noTarget");
                            if (mergedSourceObjects.Contains(replacer.gameObject))
                                BuildLog.LogWarning("ReplaceEndBoneWithEndpointPosition:validation:mergeSource");
                        }
                        break;
                    }
                    case MergePhysBone mergePhysBone:
                    {
                        using (ErrorReport.WithContextObject(mergePhysBone))
                            MergePhysBoneValidator.Validate(mergePhysBone);
                        break;
                    }
#endif
                    case MergeSkinnedMesh mergeSkinnedMesh:
                    {
                        var smr = mergeSkinnedMesh.GetComponent<SkinnedMeshRenderer>();
                        if (smr.sharedMesh)
                            BuildLog.LogWarning("MergeSkinnedMesh:warning:MeshIsNotNone", mergeSkinnedMesh);

                        if (mergeSkinnedMesh.renderersSet.GetAsSet().Contains(smr))
                            BuildLog.LogError("MergeSkinnedMesh:validation:self-recursive", mergeSkinnedMesh);
                        break;
                    }
                    case MergeBone mergeBone:
                    {
                        MergeBoneProcessor.Validate(mergeBone, root);
                        break;
                    }
                    case AvatarGlobalComponent _:
                    {
                        if (component.transform != root.transform)
                            BuildLog.LogError("AvatarGlobalComponent:NotOnAvatarRoot", component);
                        break;
                    }
                }

                if (component is INoSourceEditSkinnedMeshComponent)
                {
                    if (component.TryGetComponent<ISourceSkinnedMeshComponent>(out _))
                        BuildLog.LogError("NoSourceEditSkinnedMeshComponent:HasSourceSkinnedMeshComponent", component);
                }
            }
        }
    }
}

#if AAO_VRCSDK3_AVATARS

using UnityEngine;
using UnityEngine.Animations;

namespace Anatawa12.AvatarOptimizer
{
    internal enum ReplaceEndBoneWithEndpointPositionKind
    {
        Average,
        Override,
    }

    // The PhysBone may be produced by MergePhysBone during the build.
    [AddComponentMenu("Avatar Optimizer/AAO Replace End Bone With Endpoint Position")]
    [DisallowMultipleComponent]
    [HelpURL("https://vpm.anatawa12.com/avatar-optimizer/ja/docs/reference/replace-end-bone-with-endpoint-position/")]
    internal class ReplaceEndBoneWithEndpointPosition : AvatarTagComponent
    {
        [SerializeField]
        [AAOLocalized("ReplaceEndBoneWithEndpointPosition:prop:kind")]
        [NotKeyable]
        internal ReplaceEndBoneWithEndpointPositionKind kind = ReplaceEndBoneWithEndpointPositionKind.Average;

        [SerializeField]
        [AAOLocalized("ReplaceEndBoneWithEndpointPosition:prop:overridePosition")]
        [NotKeyable]
        internal Vector3 overridePosition = Vector3.zero;
    }
}

#endif

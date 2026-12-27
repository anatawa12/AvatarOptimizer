---
title: Replace End Bone With Endpoint Position
weight: 100
---

# Replace End Bone With Endpoint Position

This component replaces the End Bone, which is the tip bone in a PhysBone, with an Endpoint Position.

Add this component to the GameObject that has the PhysBone component.\
If there are multiple PhysBone components, the settings will be applied to all of them.

To replace the end bones of a merged PhysBone, add this component to the GameObject containing [Merge PhysBone](../merge-physbone), as well. A replacement component on a source GameObject still applies to any PhysBones remaining on that GameObject.
It operates on the resulting PhysBone after merging. No additional VRC PhysBone component is needed on that GameObject. If an older version automatically added an unused PhysBone there, remove that unused component manually.

## Benefits {#benefits}

By replacing the End Bone with an Endpoint Position, you can reduce the number of `PhysBone Affected Transforms` counted by the VRChat Performance Rank system.

## Settings {#settings}

![component.png](component.png)

### Endpoint Position Mode {#endpoint-position-mode}

Select how the value for the Endpoint Position is determined.

- `Average`\
  For each target PhysBone, calculates the average of the local positions of its End Bones and uses that value as the Endpoint Position.

- `Override`\
  Uses the manually specified value in `Endpoint Position Override` as the Endpoint Position.

### Endpoint Position Override {#endpoint-position-override}

This option is available only when `Endpoint Position Mode` is set to `Override`.

Here, you can directly enter the local position that will be used as the Endpoint Position.
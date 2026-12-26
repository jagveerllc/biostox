# Body reference geometry

The Body lens shows a woman's and a man's body from the **HuBMAP Human Reference Atlas**: the united 3D reference organ
sets, version 1.10, by Kristen Browne, Heidi Schlehlein and colleagues, under
[CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) (each set's `graph.json` says so; read 2026-12-22). Its brain
is the Allen Human Reference Atlas 3D, 2020 (RRID:SCR_017764), which the Allen Institute has licensed under CC BY 4.0
since 2022-09-01. The credit ships next to the files, in `public/assets/anatomy/LICENSE.txt`.

`scripts/anatomy/build-body.mjs` pins both source files by SHA-256 and says which of their parts draw each region, how
far the mesh is simplified and where its label points. Nothing is redrawn, generated or filled in: the source has no
stomach, skull, ribs, arm bones or feet bones, so neither does the lens.

## Rebuild

```sh
mkdir -p /tmp/hra
curl -fL https://cdn.humanatlas.io/digital-objects/ref-organ/united-female/v1.10/assets/3d-vh-f-united.glb -o /tmp/hra/3d-vh-f-united.glb
curl -fL https://cdn.humanatlas.io/digital-objects/ref-organ/united-male/v1.10/assets/3d-vh-m-united.glb -o /tmp/hra/3d-vh-m-united.glb
node scripts/anatomy/build-body.mjs /tmp/hra
node scripts/anatomy/build-body.mjs --check
```

It uses the simplifier that three.js ships, so run `npm ci` in `spa/biostox` first. The sources are 616 MB together. What
a browser loads is about 2 MB for the body on show, and only once the lens opens.

`female.webp` and `male.webp` are for browsers without 3D: transparent frames of the lens in its first position, on a
stage of 520 × 560 CSS pixels at double density. The points in `body.lens.ts` are where the labels pointed in that frame.
After a change of the meshes, take both again.

## What it doesn't say

It is a reference, not a patient. A mesh is a place to choose, not evidence that a development is about it: that comes
from the records and the rules in `docs/sources.md`.

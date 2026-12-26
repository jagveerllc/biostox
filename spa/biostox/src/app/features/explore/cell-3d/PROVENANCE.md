# Cell explorer reference and model provenance

The cell explorer is original, code-generated Three.js geometry authored for Biostox. It does not redistribute a third-party image, microscopy dataset or mesh. Geometry source is `cell.model.ts`; the project license applies.

Model context: an illustrative mammalian cell. The front membrane is removed to reveal internal compartments. It is not a specific cell type, measured cell, molecular simulation, quantitative scale model or statement about any intervention's intracellular location. Organelle sizes, shapes, quantities, spatial relationships and color are simplified. Ribosomes, membrane proteins and chromatin are enlarged for navigation. Mitochondria show exposed cristae; ER sheets and tubes and Golgi cisternae are stylized representations. No external asset is fetched at runtime.

Authoritative educational references reviewed November 2, 2026:

- [MedlinePlus Genetics: What is a cell?](https://medlineplus.gov/genetics/understanding/basics/cell/) — major cellular compartments; nuclear envelope, mitochondrial genetic material, ER, Golgi, membrane and free/ER-bound ribosomes.
- [NIGMS: The Endoplasmic Reticulum: Networking Inside the Cell](https://nigms.nih.gov/biobeat/2017/05/the-endoplasmic-reticulum-networking-inside-the-cell) — ER continuity with the nuclear envelope, sheets and tubules, ribosome association and molecular transport. Historical article published May 4, 2017. No illustrations or quoted prose copied.
- [NCI Dictionary: cell](https://www.cancer.gov/publications/dictionaries/cancer-terms/def/cell) — nuclear versus cytoplasmic context and principal organelles.

The five navigation scopes reuse the published discovery structure IDs. They do not perform classification: item associations, roles and contexts come only from `ExploreState`. The RNA scope highlights representative synthesis machinery; RNA is not asserted to occur only at ribosomes. DNA is not asserted to occur only in the nucleus. Current-result counts are the server's structure facets (unique matching items), not organelle quantities or catalog totals.

By default the scene renders on demand. Selection gently reframes the camera. The optional Orbit control rotates the model slowly while it is visible and unselected. Reduced motion disables these transitions and rotation. A metric overlay changes presentation colours and label values only. All controls and structure selection remain accessible outside WebGL; a device or context failure displays a labeled 2D render of the same model alongside the structure list. Geometries/materials, controls, resize observation, pointer listeners and queued frames are disposed on teardown.

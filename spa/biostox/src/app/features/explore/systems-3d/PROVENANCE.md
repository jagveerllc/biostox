# Ecosystem, Production, Industry, Consumer and Laboratory spatial references

The geometry in this folder is original Biostox code. There are no downloaded meshes, images, textures or copied diagrams. Positions, dimensions and colors are presentation choices; none is an observed or simulated measurement. The scenes are navigation references, not evidence for any catalog association.

The November 3 expansion adds original `industry.model.ts`, `consumer.model.ts`
and `ecosystem.context.ts` geometry. Industry is a connected campus with fuel
storage, materials fabrication, a textile mill and chemical processing. Consumer
is a roofless four-room house: kitchen, bathroom, laundry and living room. Shared
architecture and landscaping are context; furnishings and equipment supply the
selectable application groups. The ecosystem's barn and crop fields now form the
Agriculture target; its clouds form the Climate target. Mountains remain scenic
context. [How records are placed](../../../../../../../docs/sources.md#how-records-are-classified-and-placed)
describes the source mappings.
`laboratory.model.ts` adds original wet benches, sequencing equipment, a robotic
liquid-handling gantry and microscopy stations within a shared open lab. Its
four targets (`lab-benches`, `lab-sequencing`, `lab-automation`, `lab-microscopy`)
are technology contexts; the pictured equipment is not a specific vendor model.
See [Sources](../../../../../../../docs/sources.md).

Concept references reviewed November 2, 2026:

- [USGS, General Facts and Concepts about Ground Water](https://pubs.usgs.gov/circ/circ1186/html/gen_facts.html): separates unsaturated ground, the water table and saturated material. The environmental cutaway uses grains in the blue layer to represent water in pore spaces, not a cavern of free water. It omits capillary-fringe and flow complexity; it is not a hydrological model.
- [USGS, Groundwater Basics](https://www.usgs.gov/mission-areas/water-resources/science/groundwater-basics): groundwater occurs within several kinds of saturated rock or sediment. The scene illustrates one permeable sediment context rather than a universal stratigraphy.
- [DOE, Full Text Glossary](https://www.energy.gov/cmei/fuels/full-text-glossary): biological conversion and separation are distinct process concepts. The production scene separates cultivation from recovery and outputs; its connecting pipe geometry is illustrative.
- [NLR, Advantaged Chemical Conversion Pilot Plant](https://www.nlr.gov/bioenergy/advantaged-chemical-conversion-pilot-plant): documents seed and fermentation vessels, separation equipment and related laboratories. The scene draws generic equipment types, not this facility, its capacity or its layout.
- [FDA, Biotechnology Inspection Guide, 1991](https://www.fda.gov/inspections-compliance-enforcement-and-criminal-investigations/inspection-guides/biotechnology-inspection-guide-1191): describes fermentation, recovery and purification as distinct operations. Used only for historical equipment/process context, not present regulatory guidance.

The original five selectable scopes remain `soil`, `water`, `cultivation`,
`products`, `quality`. Ecosystem also includes `agriculture` and `climate`.
Industry adds `industry-fuels`, `industry-materials`,
`industry-textiles`, `industry-chemicals`; Consumer adds `consumer-food`,
`consumer-care`, `consumer-cleaning`, `consumer-living`. Source-supported
application mappings are described in
[Sources](../../../../../../../docs/sources.md#how-records-are-classified-and-placed).
All mesh selection and named controls call the shared discovery action. The
rendering code never classifies catalog records, creates associations or infers
geography. Per-scope counts are unique items within the current returned result
set and are labeled that way, not total corpus coverage. Network, Body and Cell
mappings remain independently qualified.

The 3D renderer uses the installed Three.js version, loads only after mounting, renders on interaction by default, and disposes observers, controls, geometry, materials, shadow maps and its canvas. The named selectors remain available without WebGL. Selection gently reframes the camera. Orbit is opt-in and pauses on selection. Reduced motion disables both transitions and rotation. Metric colours and labels represent the current data frame from Explore.

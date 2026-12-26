import type { ModelLens, ModelLensId } from '../model/model.types';

export type SystemsLens = Exclude<ModelLensId, 'body' | 'cell'>;

const ABOUT = {
  text: 'Original Biostox geometry for spatial exploration. Scale, equipment and materials are illustrative. A model selection is a search scope; each result states its own evidence and context.',
};

export const SYSTEMS: Record<SystemsLens, ModelLens> = {
  ecosystem: {
    eyebrow: 'Environmental systems',
    title: 'Explore an ecosystem',
    tag: 'Conceptual 3D model',
    model: 'Environmental cutaway',
    glow: '#1b493d',
    guide: {
      eyebrow: 'Explore the environment',
      title: 'Where does the work happen?',
      intro:
        'Explore soil, water, agriculture and climate. The farm stands for agriculture, the clouds for climate research.',
    },
    parts: [
      {
        id: 'soil',
        label: 'Soil & root zone',
        short: 'Soil',
        note: 'Where minerals, organic matter, roots and microbial communities meet.',
        detail:
          'Explore work associated with soil and source areas. The evidence distinguishes biological processes, monitoring and physical remediation.',
        color: '#b9ce8b',
        slot: { left: true, top: 62 },
      },
      {
        id: 'water',
        label: 'Water & groundwater',
        short: 'Water',
        note: 'Surface water and the water held within saturated sediments below.',
        detail:
          'Explore water-related research and remediation. The blue section represents water-filled pore spaces, not an underground lake.',
        color: '#7cc9df',
        slot: { left: false, top: 80 },
      },
      {
        id: 'agriculture',
        label: 'Agriculture',
        note: 'Crop improvement, agricultural microbes and healthier farming systems.',
        detail:
          'Explore developments in crops and agricultural systems, from gene editing and crop protection to microbial inoculants and soil management.',
        color: '#c5ce8b',
        slot: { left: true, top: 40 },
      },
      {
        id: 'climate',
        label: 'Climate',
        note: 'Climate impacts on living systems, warming responses and carbon sequestration.',
        detail:
          'Explore climate research across the biosphere. The clouds mark this topic; individual sources describe the environments and processes being studied.',
        color: '#d7e4df',
        slot: { left: false, top: 14 },
      },
    ],
    about: [
      ABOUT,
      {
        text: 'Groundwater concepts:',
        link: { label: 'USGS', href: 'https://pubs.usgs.gov/circ/circ1186/html/gen_facts.html' },
      },
    ],
  },
  bioprocess: {
    eyebrow: 'Bioprocess systems',
    title: 'Explore production',
    tag: 'Conceptual 3D model',
    model: 'Bioprocess model',
    glow: '#0f4f54',
    guide: {
      eyebrow: 'Choose a stage',
      title: 'Follow the process',
      intro:
        'A reference process from cultivation to recovery, with quality oversight. Equipment varies by process.',
    },
    parts: [
      {
        id: 'cultivation',
        label: 'Cultivation',
        note: 'Cells or microorganisms transform inputs under controlled conditions.',
        detail:
          'Explore culture systems, fermentation and related research. The vessel is a reference for this stage; it does not depict a particular facility.',
        color: '#9ed6c2',
        slot: { left: true, top: 24 },
      },
      {
        id: 'products',
        label: 'Recovery & products',
        short: 'Recovery',
        note: 'Separate, recover and prepare the intended outputs of a process.',
        detail:
          'Explore developments associated with products and outputs. An item’s evidence determines whether it describes a planned, experimental or established process.',
        color: '#d6bd8a',
        slot: { left: false, top: 52 },
      },
      {
        id: 'quality',
        label: 'Quality & assessment',
        short: 'Quality',
        note: 'Measurements and assessment connect materials, processing and outputs.',
        detail:
          'Explore analytical, quality and regulatory context. The instrument station represents oversight across stages, not an approval or a measured operating state.',
        color: '#aaa4e0',
        slot: { left: false, top: 30 },
      },
    ],
    about: [
      ABOUT,
      {
        text: 'Bioprocess concepts:',
        link: { label: 'DOE', href: 'https://www.energy.gov/cmei/fuels/full-text-glossary' },
      },
      {
        text: 'Pilot-plant equipment:',
        link: {
          label: 'NLR',
          href: 'https://www.nlr.gov/bioenergy/advantaged-chemical-conversion-pilot-plant',
        },
      },
    ],
  },
  industry: {
    eyebrow: 'Industrial biotechnology',
    title: 'Explore industry',
    tag: 'Conceptual 3D model',
    model: 'Industrial biotechnology campus',
    glow: '#463d30',
    guide: {
      eyebrow: 'Choose an industry',
      title: 'Biology at industrial scale',
      intro:
        'A connected campus for fuels, materials, fibers and chemicals. Explore the applications behind the infrastructure.',
    },
    parts: [
      {
        id: 'industry-fuels',
        label: 'Fuels & energy',
        short: 'Fuels',
        note: 'Biological routes to fuels, renewable feedstocks and energy carriers.',
        detail:
          'Explore fuel research and announcements. Each source distinguishes a research proposal, a pilot and commercial production.',
        color: '#d9b66e',
        slot: { left: true, top: 16 },
      },
      {
        id: 'industry-materials',
        label: 'Biomaterials',
        note: 'Biobased polymers, composites and alternatives to conventional materials.',
        detail:
          'Explore materials and manufacturing developments. Feedstock origin, performance and end-of-life claims remain specific to each source.',
        color: '#9ac7ad',
        slot: { left: true, top: 42 },
      },
      {
        id: 'industry-textiles',
        label: 'Textiles & fibers',
        short: 'Textiles',
        note: 'Fibers, fabrics and textile processes shaped by biology.',
        detail:
          'Explore biofabrication, fibers and textile processing. This model illustrates an application area, not a particular mill.',
        color: '#b0add5',
        slot: { left: false, top: 58 },
      },
      {
        id: 'industry-chemicals',
        label: 'Biobased chemicals',
        short: 'Chemicals',
        note: 'Biocatalysis and biological production of useful chemicals and ingredients.',
        detail:
          'Explore chemical production and conversion. Laboratory results and announced capacity are distinguished by the source evidence.',
        color: '#83bdd2',
        slot: { left: false, top: 26 },
      },
    ],
    about: [ABOUT],
  },
  consumer: {
    eyebrow: 'Biotechnology at home',
    title: 'Explore everyday life',
    tag: 'Conceptual 3D model',
    model: 'Consumer biotechnology house cutaway',
    glow: '#57393a',
    guide: {
      eyebrow: 'Explore the home',
      title: 'Everyday objects. New possibilities.',
      intro:
        'A house cutaway connecting food, personal care, cleaning and home materials to biotechnology developments.',
    },
    parts: [
      {
        id: 'consumer-food',
        label: 'Food & nutrition',
        short: 'Food',
        note: 'Fermented foods, alternative proteins and nutrition ingredients.',
        detail:
          'Explore food and ingredient developments. The kitchen is an application context; each record states what was studied or announced.',
        color: '#d7ad74',
        slot: { left: true, top: 20 },
      },
      {
        id: 'consumer-care',
        label: 'Personal care',
        note: 'Biotechnology in skincare, cosmetics and personal-care ingredients.',
        detail:
          'Explore personal-care materials and ingredients. An ingredient announcement does not establish a health or efficacy claim.',
        color: '#c1aed4',
        slot: { left: false, top: 26 },
      },
      {
        id: 'consumer-cleaning',
        label: 'Home cleaning',
        short: 'Cleaning',
        note: 'Enzymes, biosurfactants and biobased household cleaning ingredients.',
        detail:
          'Explore cleaning developments with their stated applications. Household objects are illustrative and do not endorse a particular product.',
        color: '#85c2cd',
        slot: { left: false, top: 60 },
      },
      {
        id: 'consumer-living',
        label: 'Home materials',
        short: 'Materials',
        note: 'Biobased furnishings, textiles and materials for everyday spaces.',
        detail:
          'Explore materials with source-supported home or furnishing applications. A material’s presence here does not imply widespread availability.',
        color: '#aabd87',
        slot: { left: true, top: 46 },
      },
    ],
    about: [ABOUT],
  },
  laboratory: {
    eyebrow: 'Tools of discovery',
    title: 'Explore the laboratory',
    tag: 'Conceptual 3D model',
    model: 'Biotechnology laboratory cutaway',
    glow: '#303e6a',
    guide: {
      eyebrow: 'Choose a technology',
      title: 'Inside the modern lab',
      intro:
        'From sample preparation to sequencing, automation and imaging. Explore the instruments and methods advancing research.',
    },
    parts: [
      {
        id: 'lab-benches',
        label: 'Benches & reagents',
        short: 'Benches',
        note: 'Sample preparation, assay reagents and tools for work at the bench.',
        detail:
          'Explore developments in laboratory methods, reagents and bench equipment. Each result identifies the technique or product described by its source.',
        color: '#a8cab2',
        slot: { left: true, top: 16 },
      },
      {
        id: 'lab-sequencing',
        label: 'Sequencing',
        note: 'Sequencing instruments, library preparation and ways to read DNA or RNA.',
        detail:
          'Explore sequencing technology and workflows. Using genomic data alone does not place a study on this instrument.',
        color: '#91bedb',
        slot: { left: false, top: 26 },
      },
      {
        id: 'lab-automation',
        label: 'Lab automation',
        short: 'Automation',
        note: 'Robotic liquid handling, automated workflows and laboratory robotics.',
        detail:
          'Explore physical laboratory automation. Software-only analyses and unrelated robotics are not treated as lab equipment developments.',
        color: '#d5b583',
        slot: { left: true, top: 36 },
      },
      {
        id: 'lab-microscopy',
        label: 'Microscopy',
        note: 'Microscopes and imaging methods that reveal cells and biological structures.',
        detail:
          'Explore microscopy and instrument developments with their stated imaging context. The model represents a technology area, not a specific vendor instrument.',
        color: '#b7a7d2',
        slot: { left: false, top: 58 },
      },
    ],
    about: [ABOUT],
  },
};

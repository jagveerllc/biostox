import type { ModelLens, ModelPart, ModelVariant } from '../model/model.types';

/** A picture of a body, with where each label points in percent. */
function diagram(src: string, alt: string, points: Record<string, [number, number]>) {
  return {
    src,
    alt,
    width: 1040,
    height: 1120,
    points: Object.entries(points).map(([id, [x, y]]) => ({ id, x, y, visible: true })),
  };
}

const FEMALE: ModelVariant = {
  id: 'female',
  label: 'Female',
  model: 'Human Reference Atlas adult female anatomy',
  diagram: diagram('assets/anatomy/female.webp', 'Female anatomy, front view', {
    skin: [57.25, 45.73],
    brain: [49.58, 7.88],
    eyes: [52.09, 8.91],
    breast: [43.42, 29.32],
    lungs: [46.78, 25.28],
    heart: [52.15, 27.88],
    liver: [48.6, 33.82],
    kidneys: [54.61, 39.76],
    pancreas: [51.3, 37.12],
    bowel: [50.54, 42.64],
    bladder: [49.45, 51.44],
    uterus: [49.58, 49.5],
    blood: [53.02, 30.4],
    bones: [42.03, 67.48],
  }),
};
const MALE: ModelVariant = {
  id: 'male',
  label: 'Male',
  model: 'Human Reference Atlas adult male anatomy',
  diagram: diagram('assets/anatomy/male.webp', 'Male anatomy, front view', {
    skin: [57.25, 40.8],
    brain: [49.6, 7.44],
    eyes: [51.78, 8.4],
    lungs: [46.31, 25.46],
    heart: [50.64, 26.23],
    liver: [47.13, 31.28],
    kidneys: [53.63, 36.48],
    pancreas: [50.5, 32.42],
    bowel: [50.29, 38.37],
    bladder: [49.76, 49.1],
    prostate: [49.94, 49.51],
    blood: [50.89, 28.01],
    bones: [42.86, 66.46],
  }),
};

// Fixed lanes keep the labels apart while leader lines track the rotating model. Regions that only one body has may
// share a place.
const left = (top: number) => ({ left: true, top });
const right = (top: number) => ({ left: false, top });
const PARTS: readonly ModelPart[] = [
  { id: 'brain', label: 'Brain', color: '#f49c79', note: 'Head', slot: right(8) },
  { id: 'eyes', label: 'Eyes', color: '#bfe9ff', note: 'Head', slot: right(17) },
  { id: 'heart', label: 'Heart', color: '#ef4252', note: 'Thorax', slot: right(26) },
  { id: 'lungs', label: 'Lungs', color: '#58ace3', note: 'Thorax', slot: left(20) },
  {
    id: 'breast',
    label: 'Breast',
    color: '#f2a0b5',
    note: 'Thorax, on the female body',
    slot: left(30),
    variant: FEMALE.id,
  },
  { id: 'liver', label: 'Liver', color: '#cd7144', note: 'Abdomen', slot: left(40) },
  { id: 'pancreas', label: 'Pancreas', color: '#ffc965', note: 'Abdomen', slot: left(50) },
  { id: 'kidneys', label: 'Kidneys', color: '#b28ae8', note: 'Abdomen', slot: right(44) },
  { id: 'bowel', label: 'Bowel', color: '#dba7a0', note: 'Abdomen', slot: right(53) },
  { id: 'bladder', label: 'Bladder', color: '#e6d36a', note: 'Pelvis', slot: right(62) },
  {
    id: 'uterus',
    label: 'Uterus and ovaries',
    color: '#d67bc0',
    note: 'Pelvis, on the female body',
    slot: left(60),
    variant: FEMALE.id,
  },
  {
    id: 'prostate',
    label: 'Prostate',
    color: '#9bd17c',
    note: 'Pelvis, on the male body',
    slot: left(60),
    variant: MALE.id,
  },
  { id: 'blood', label: 'Blood', color: '#e8707f', note: 'Vessels', slot: right(35) },
  { id: 'bones', label: 'Bones and joints', color: '#e9dcc0', note: 'Skeleton', slot: left(70) },
  { id: 'skin', label: 'Skin', color: '#4fbbda', note: 'Whole body', slot: right(71) },
];

export const BODY: ModelLens = {
  ...FEMALE,
  eyebrow: 'Human anatomy',
  title: 'Explore the body',
  glow: '#11485b',
  guide: {
    eyebrow: 'Anatomical structures',
    title: 'Choose an organ',
    intro: 'Choose an organ to see the developments about it.',
  },
  parts: PARTS,
  variants: { label: 'Reference body', models: [FEMALE, MALE] },
  shell: 'Body outline',
  about: [
    {
      text: 'Adult reference bodies of the Human Reference Atlas. Colors aid navigation. A reference is not patient-specific, and geometry does not establish a research association.',
    },
    {
      text: 'The atlas has no stomach yet, and its skeleton has no skull, ribs, arms or feet, so the models show none.',
    },
    {
      text: 'HuBMAP Human Reference Atlas, 3D reference organs 1.10, by Kristen Browne, Heidi Schlehlein and colleagues. The brain is the Allen Human Reference Atlas 3D, 2020, © Allen Institute for Brain Science. Both are licensed under',
      link: {
        label: 'CC Attribution 4.0 International',
        href: 'https://creativecommons.org/licenses/by/4.0/',
      },
    },
    {
      text: 'The meshes are grouped into regions and simplified for display. The 2D diagrams are pictures of the same models.',
      link: {
        label: 'View the anatomical source',
        href: 'https://humanatlas.io/3d-reference-library',
      },
    },
  ],
};

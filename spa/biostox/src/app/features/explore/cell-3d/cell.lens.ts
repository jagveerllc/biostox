import type { ModelLens } from '../model/model.types';

export const CELL: ModelLens = {
  eyebrow: 'Cellular biology',
  title: 'Inside the cell',
  tag: 'Mammalian cell · cutaway',
  model: 'Mammalian cell cutaway, organelles enlarged',
  glow: '#3d3069',
  guide: {
    eyebrow: 'Start with a structure',
    title: 'Explore its biology',
    intro: 'Choose a compartment or function to see the developments about it.',
  },
  parts: [
    {
      id: 'cell-genome',
      label: 'Nucleus / DNA',
      short: 'Nucleus',
      color: '#b9a3d0',
      note: 'Genetic information',
      detail:
        'Explore DNA and nuclear biology. The nucleus contains most cellular DNA; mitochondria also contain their own genome.',
      slot: { left: true, top: 52 },
    },
    {
      id: 'cell-boundary',
      label: 'Cell membrane',
      short: 'Membrane',
      color: '#83b8b3',
      note: 'Exchange & signalling',
      detail:
        'Explore the boundary between a cell and its surroundings, including membrane channels and receptors.',
      slot: { left: true, top: 21 },
    },
    {
      id: 'cell-energy',
      label: 'Mitochondria',
      color: '#d4a17e',
      note: 'Cellular energy',
      detail:
        'Explore mitochondrial biology. The inner membrane folds into cristae; this cutaway makes those folds visible.',
      slot: { left: false, top: 73 },
    },
    {
      id: 'cell-rna',
      label: 'RNA / protein synthesis',
      short: 'Ribosomes',
      color: '#d5c192',
      note: 'From instructions to proteins',
      detail:
        'Explore RNA biology and protein synthesis. Ribosomes are shown free in the cytoplasm and attached to the ER; RNA activity is not confined to these locations.',
      slot: { left: true, top: 80 },
    },
    {
      id: 'cell-trafficking',
      label: 'Processing / trafficking',
      short: 'ER & Golgi',
      color: '#8daac8',
      note: 'Processing & transport',
      detail:
        'Explore protein processing and transport. Folded ER membranes connect to the nuclear envelope; the Golgi sorts and packages molecules into vesicles.',
      slot: { left: false, top: 18 },
    },
  ],
  shell: 'Membrane',
  diagram: {
    src: 'assets/cell/cell.webp',
    alt: 'Mammalian cell cutaway',
    width: 1040,
    height: 912,
    points: [
      { id: 'cell-genome', x: 42.23, y: 47.27, visible: true },
      { id: 'cell-boundary', x: 9.26, y: 35.94, visible: true },
      { id: 'cell-rna', x: 44.22, y: 72.09, visible: true },
      { id: 'cell-trafficking', x: 64.4, y: 32.56, visible: true },
      { id: 'cell-energy', x: 71.78, y: 56.54, visible: true },
    ],
  },
  about: [
    {
      text: 'An illustrative mammalian cell, with the front membrane removed to reveal internal structures. Shape, scale, positions and quantities vary between cells. This is not a measured cell or a molecular simulation.',
    },
    {
      text: 'The 3D parts are navigation aids. A result’s source and context determine its biological relevance.',
    },
    {
      text: 'Cell reference:',
      link: {
        label: 'MedlinePlus',
        href: 'https://medlineplus.gov/genetics/understanding/basics/cell/',
      },
    },
    {
      text: 'ER reference:',
      link: {
        label: 'NIGMS',
        href: 'https://nigms.nih.gov/biobeat/2017/05/the-endoplasmic-reticulum-networking-inside-the-cell',
      },
    },
  ],
};

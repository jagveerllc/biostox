import type { ExploreUrlState } from '../explore-url';

export interface JourneyStop {
  title: string;
  hint: string;
  /** What Explore shows; the rest of its filters are off. */
  view: Partial<ExploreUrlState>;
  /** A page of the workspace beside Explore. */
  page?: { path: string[]; label: string };
}
/** Stops in Explore, each with something to look for. */
export interface Journey {
  title: string;
  stops: JourneyStop[];
}

/** Each stop runs an ordinary Explore query. No fixed record ids or synthetic totals. */
export const JOURNEYS: Journey[] = [
  {
    title: 'Research to medicine',
    stops: [
      {
        title: 'Look inside the cell',
        view: { lens: 'cell', structure: 'cell-genome' },
        hint: 'Select the nucleus to see how records describe DNA. Open a record to check the passage that linked it here.',
      },
      {
        title: 'Read the genome',
        view: { lens: 'laboratory', structure: 'lab-sequencing' },
        hint: 'What can sequencing tell researchers? Read a source to see which tool or technique the record describes.',
      },
      {
        title: 'From study to approval',
        view: { lens: 'network', structure: 'cell-genome', kinds: ['ClinicalStudy'] },
        hint: 'A registration describes a study. For an example of how an approval is documented, open Casgevy and compare a registry entry with the FDA letter for the same indication.',
        page: { path: ['programs', 'casgevy'], label: 'Casgevy approvals' },
      },
    ],
  },
  {
    title: 'Biotech at home',
    stops: [
      {
        title: 'Explore the kitchen',
        view: { lens: 'consumer', structure: 'consumer-food' },
        hint: 'Inspect food and nutrition products. Which examples come from companies, and which come from public agencies?',
      },
      {
        title: 'Look under the sink',
        view: { lens: 'consumer', structure: 'consumer-cleaning' },
        hint: 'Compare cleaning products. Read the original sources to see who made each claim.',
      },
      {
        title: 'Trace the materials',
        view: { lens: 'industry', structure: 'industry-materials' },
        hint: 'Explore biomaterials in industry. Use the source details to separate research projects from product announcements.',
      },
    ],
  },
  {
    title: 'Follow the funding',
    stops: [
      {
        title: 'Find research awards',
        view: { lens: 'network', kinds: ['ResearchAward'] },
        hint: 'Select a university to find its awards and the other subjects named in them. A table of all of them shows who gets the most.',
        page: { path: ['funding'], label: 'Who gets the funding' },
      },
      {
        title: 'Map the awardees',
        view: { lens: 'globe', kinds: ['ResearchAward'] },
        hint: 'Choose a marker to explore a city. Awards use the recipient’s location, which can differ from the project site.',
      },
      {
        title: 'See what gets funded',
        view: { lens: 'ecosystem', kinds: ['ResearchAward'], structure: 'soil' },
        hint: 'Inspect a soil research award and check the funder, date and any reported amount in its source details.',
      },
    ],
  },
  {
    title: 'Manufacturing',
    stops: [
      {
        title: 'Start with cultivation',
        view: { lens: 'bioprocess', structure: 'cultivation' },
        hint: 'Select the cultivation area to see records linked to production and growth.',
      },
      {
        title: 'Examine quality controls',
        view: { lens: 'bioprocess', structure: 'quality' },
        hint: 'Switch to the quality area. Open a record to see why its source belongs here.',
      },
      {
        title: 'Compare industrial uses',
        view: { lens: 'industry', structure: 'industry-chemicals' },
        hint: 'Explore biobased chemicals, then choose another application in the guide to compare the evidence.',
      },
    ],
  },
  {
    title: 'Global clinical research',
    stops: [
      {
        title: 'Locate clinical studies',
        view: { lens: 'globe', kinds: ['ClinicalStudy'] },
        hint: 'Rotate the globe or select a place from the list to find study sites. A single study can have many sites.',
      },
      {
        title: 'Connect studies by subject',
        view: { lens: 'network', kinds: ['ClinicalStudy'] },
        hint: 'Compare sponsors and conditions across registered studies. Select a subject to see shared mentions.',
      },
      {
        title: 'Meet the listed sponsors',
        view: { lens: 'markets', kinds: ['ClinicalStudy'] },
        hint: 'Select a company. Its verified links can include lead sponsors and collaborators. Check each role on the record.',
      },
    ],
  },
];

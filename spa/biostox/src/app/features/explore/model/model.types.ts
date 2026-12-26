import type * as THREE from 'three';
import type { SceneOverlay } from '../scene-overlay';
import type { ModelOverlay } from './model-overlay';

/** The lenses whose stage is a 3D model with parts to pick. */
export type ModelLensId =
  'body' | 'cell' | 'ecosystem' | 'bioprocess' | 'industry' | 'consumer' | 'laboratory';

/** A structure people can pick in a model. */
export interface ModelPart {
  /** The structure's id in Explore's taxonomy. */
  id: string;
  label: string;
  /** The name on the model, when the label is long. */
  short?: string;
  /** One line under the name in the list. */
  note: string;
  /** What the lens says about the part once it is chosen. */
  detail?: string;
  color: string;
  /** The label's place beside the model: which side, and how far down in percent. */
  slot: { left: boolean; top: number };
  /** The only variant of the model that has this part. */
  variant?: string;
}

/** One of the models that a lens can show in turn, such as a woman's and a man's body. */
export interface ModelVariant extends Pick<ModelLens, 'model' | 'diagram'> {
  id: string;
  label: string;
}

/** What a model lens says around its model. */
export interface ModelLens {
  eyebrow: string;
  title: string;
  /** What kind of model it is, unless the choice of variants says so. */
  tag?: string;
  /** The model in a few words, for people who can't see it. */
  model: string;
  /** The colour behind the model. */
  glow: string;
  guide: { eyebrow: string; title: string; intro: string };
  parts: readonly ModelPart[];
  /** The models to choose from, for a lens with more than one, under the name of the choice. */
  variants?: { label: string; models: readonly ModelVariant[] };
  /** The name of the outer surface people can hide, for a model that has one. */
  shell?: string;
  /** A picture with the same labels, for browsers without 3D. */
  diagram?: { src: string; alt: string; width: number; height: number; points: ModelPoint[] };
  /** "About this model": each paragraph may end in a link. */
  about: readonly { text: string; link?: { label: string; href: string } }[];
}

/** What people chose to see of a model. */
export interface ModelView {
  selected: string | null;
  /** Hide every part but the selected one. */
  isolated: boolean;
  /** Show the outer surface of a model that has one. */
  shell: boolean;
}

/** Where a part's label points, in percentages of the stage. */
export interface ModelPoint {
  id: string;
  x: number;
  y: number;
  visible: boolean;
}

export interface ModelCallbacks {
  select(id: string): void;
  hover(id: string | null): void;
  labels(points: ModelPoint[]): void;
  /** The browser took the 3D context away. */
  unavailable(): void;
}

export interface ModelController {
  update(view: ModelView): void;
  setOverlay(values: SceneOverlay): void;
  setMotion(reduced: boolean, orbit: boolean): void;
  focus(id: string): void;
  reset(): void;
  rotate(horizontal: number, vertical: number): void;
  zoom(factor: number): void;
  dispose(): void;
}

/** One lens's geometry, light and framing. `ModelStage` draws it and handles the camera, picking and labels. */
export interface ModelScene {
  /** Everything there is to see. The objects of a part carry its id in `userData.part`, themselves or on a parent. */
  root: THREE.Object3D;
  parts: ReadonlyMap<string, THREE.Object3D>;
  anchors: ReadonlyMap<string, THREE.Vector3>;
  /** What Focus frames where that isn't the whole part. */
  focuses?: ReadonlyMap<string, THREE.Object3D>;
  lights: readonly THREE.Light[];
  /** Vertical field of view in degrees, the near and far planes, and how far the camera may go and tilt (in radians). */
  camera: {
    fov: number;
    planes: readonly [number, number];
    distance: readonly [number, number];
    tilt: readonly [number, number];
  };
  /** Where the camera stands to see the whole model on a stage of this shape. */
  overview(aspect: number): { target: THREE.Vector3; offset: THREE.Vector3 };
  /** Applies the choices, the pointer's part and the metric's colours to the materials. */
  style(view: ModelView, hovered: string | null, overlay: ModelOverlay): void;
  /** A part that lets the pointer through to what is inside it, unless it is the selected one. */
  seeThrough?: string;
  /** A part of many small pieces, outlined finely. */
  fine?: string;
}

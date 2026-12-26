import * as THREE from 'three';
import type { ModelScene } from '../model/model.types';
import { BODY } from './body.lens';

/** What `scripts/anatomy/build-body.mjs` wrote about a body: where each region is in the file, in metres on a grid. */
interface Region {
  id: string;
  /** Where the label's line ends. */
  anchor: [number, number, number];
  minimum: [number, number, number];
  step: number;
  positions: Block;
  indices: Block;
}
interface Block {
  offset: number;
  bytes: number;
  count: number;
}
interface Bodies {
  version: number;
  bodies: Record<string, { parts: Region[] }>;
}

type Organ = THREE.Mesh<THREE.BufferGeometry, THREE.MeshStandardMaterial>;

/** One of the bundled reference bodies. A mesh is a place to choose, not evidence about it. */
export async function loadBodyScene(body: string): Promise<ModelScene> {
  const [description, packed] = await Promise.all([
    fetch('/assets/anatomy/bodies.json'),
    fetch(`/assets/anatomy/${body}.bin.gz`),
  ]);
  if (!description.ok || !packed.ok) throw new Error('Anatomy assets are unavailable.');
  const { version, bodies }: Bodies = await description.json();
  if (version !== 2) throw new Error('Unsupported anatomy asset.');
  const bytes = await decodeAsset(packed);
  const root = new THREE.Group();
  const organs = new Map<string, Organ>();
  for (const region of bodies[body].parts) {
    const organ = readMesh(region, bytes);
    organs.set(region.id, organ);
    root.add(organ);
  }
  const bounds = new THREE.Box3().setFromObject(organs.get('skin')!);
  const center = bounds.getCenter(new THREE.Vector3());
  const height = bounds.getSize(new THREE.Vector3()).y;

  const key = new THREE.DirectionalLight(0xfff3df, 2.9);
  key.position.set(-4, 3, 2.5);
  const rim = new THREE.DirectionalLight(0x80e9ff, 3.5);
  rim.position.set(2, 2, -3);
  const fill = new THREE.DirectionalLight(0xb9d9ff, 0.45);
  fill.position.set(3, 0, 2);

  const camera: ModelScene['camera'] = {
    fov: 32,
    planes: [0.01, 20],
    distance: [0.12, 7],
    tilt: [0.15, Math.PI - 0.15],
  };
  return {
    root,
    parts: organs,
    anchors: new Map(
      bodies[body].parts.map(({ id, anchor }) => [id, new THREE.Vector3(...anchor)])
    ),
    lights: [new THREE.HemisphereLight(0xc9def7, 0x445e80, 1.1), key, rim, fill],
    camera,
    overview: () => {
      const distance = (height / (2 * Math.tan(THREE.MathUtils.degToRad(camera.fov / 2)))) * 1.1;
      return { target: center, offset: new THREE.Vector3(0.13, 0, distance) };
    },
    // Transparent reference skin does not intercept the organ being investigated.
    seeThrough: 'skin',
    style: (view, hoveredId, overlay) => {
      for (const [id, organ] of organs) {
        const { material } = organ;
        const skin = id === 'skin',
          selected = id === view.selected,
          hovered = id === hoveredId;
        organ.visible = skin ? view.shell || selected : !view.isolated || selected;
        organ.renderOrder = skin ? 2 : selected ? 1 : 0;
        material.transparent = skin || (!!view.selected && !selected);
        material.depthWrite = !material.transparent;
        if (skin) material.opacity = selected ? 0.8 : view.selected ? 0.035 : hovered ? 0.22 : 0.14;
        else material.opacity = !material.transparent ? 1 : hovered ? 0.45 : 0.09;
        material.emissive.set(selected || !hovered ? material.color : 0x41daca);
        material.emissiveIntensity = selected ? 0.22 : hovered ? 0.26 : id === 'brain' ? 0.16 : 0;
        overlay.apply(id, material, selected || hovered);
      }
    },
  };
}

async function decodeAsset(response: Response): Promise<ArrayBuffer> {
  // fetch automatically decodes Content-Encoding; opaque .gz delivery still needs decoding.
  const payload = await response.arrayBuffer();
  const signature = new Uint8Array(payload, 0, Math.min(2, payload.byteLength));
  return signature[0] === 0x1f && signature[1] === 0x8b
    ? new Response(
        new Blob([payload]).stream().pipeThrough(new DecompressionStream('gzip'))
      ).arrayBuffer()
    : payload;
}

/** Reads zigzag varints, each the difference to the value `stride` places before it. */
function readDeltas(bytes: Uint8Array, count: number, stride: number): Uint32Array {
  const values = new Uint32Array(count);
  const previous = new Array<number>(stride).fill(0);
  let cursor = 0;
  for (let i = 0; i < count; i++) {
    let value = 0,
      shift = 0,
      next: number;
    do {
      next = bytes[cursor++];
      value |= (next & 127) << shift;
      shift += 7;
    } while (next & 128);
    previous[i % stride] += value & 1 ? -(value + 1) / 2 : value / 2;
    values[i] = previous[i % stride];
  }
  return values;
}

function readMesh({ id, minimum, step, positions, indices }: Region, file: ArrayBuffer): Organ {
  const read = ({ offset, bytes, count }: Block, stride: number) =>
    readDeltas(new Uint8Array(file, offset, bytes), count, stride);
  const points = Float32Array.from(read(positions, 3), (v, i) => minimum[i % 3] + v * step);
  const geometry = new THREE.BufferGeometry();
  geometry.setAttribute('position', new THREE.BufferAttribute(points, 3));
  geometry.setIndex(new THREE.BufferAttribute(read(indices, 1), 1));
  geometry.computeVertexNormals();
  const skin = id === 'skin';
  const material = new THREE.MeshStandardMaterial({
    color: BODY.parts.find((part) => part.id === id)?.color,
    roughness: id === 'brain' ? 0.85 : 0.46,
    metalness: 0.03,
    side: skin ? THREE.FrontSide : THREE.DoubleSide,
  });
  if (skin) showSilhouette(material);
  const organ = new THREE.Mesh(geometry, material);
  organ.userData['part'] = id;
  return organ;
}

/** Keeps the skin faint directly over the organs, with a stronger silhouette at grazing angles as the camera turns. */
function showSilhouette(material: THREE.MeshStandardMaterial): void {
  material.onBeforeCompile = (shader) => {
    shader.vertexShader =
      'varying float height;\n' +
      shader.vertexShader.replace(
        '#include <begin_vertex>',
        '#include <begin_vertex>\nheight = position.y;'
      );
    shader.fragmentShader =
      'varying float height;\n' +
      shader.fragmentShader.replace(
        '#include <opaque_fragment>',
        `float rim = pow(max(0.0, 1.0 - abs(dot(normal, normalize(vViewPosition)))), 2.0);
         float contour = smoothstep(0.65, 1.0, cos(height * 360.0));
         outgoingLight += vec3(0.09, 0.78, 0.95) * (rim + 0.09 * contour);
         diffuseColor.a = min(1.0, diffuseColor.a * (1.0 + 3.5 * rim));
         #include <opaque_fragment>`
      );
  };
}

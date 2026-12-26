#!/usr/bin/env node
// Builds the Body lens's meshes from the Human Reference Atlas's united bodies: a woman's and a man's.
//
//   node scripts/anatomy/build-body.mjs <folder with the two source files>
//   node scripts/anatomy/build-body.mjs --check
//
// The folder holds the files of SOURCES under their own names; each must have the pinned SHA-256. The meshes of a region
// are joined, welded, simplified (with the simplifier that three.js ships), moved so that the feet stand on 0 and
// written as whole steps of a grid. --check reads what is committed and needs no source files.
import { createHash } from 'node:crypto';
import { readFileSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { gunzipSync, gzipSync } from 'node:zlib';

const ROOT = resolve(import.meta.dirname, '../..');
const ASSETS = join(ROOT, 'spa/biostox/public/assets/anatomy');
const THREE = join(ROOT, 'spa/biostox/node_modules/three');
const FILES = 'https://cdn.humanatlas.io/digital-objects/ref-organ/';

const SOURCES = {
  female: {
    prefix: 'VH_F_',
    url: FILES + 'united-female/v1.10/assets/3d-vh-f-united.glb',
    sha256: '95f0c3d2f918582608692ca1139e8bdb18c147a16470e9ee9af8b276bd77c422',
  },
  male: {
    prefix: 'VH_M_',
    url: FILES + 'united-male/v1.10/assets/3d-vh-m-united.glb',
    sha256: 'fae3ac193835e9e24cd13a0d0f11e6788183b290b0691b9b83ec81d907d94581',
  },
};

/**
 * Each region: the source's parts that draw it (without the body's prefix; a part brings what is under it), how many
 * triangles it may keep, and where its label points if not at its middle: the side of a pair (-1 is the body's right, the
 * viewer's left) and how far up the region (0 to 1). Parts that lie inside another one, such as the chambers of the eye,
 * are left out.
 */
const REGIONS = [
  { id: 'skin', triangles: 60_000, parts: ['skin'], side: 1 },
  { id: 'brain', triangles: 70_000, parts: ['Allen_brain'] },
  { id: 'eyes', triangles: 9_000, parts: [/^(sclera|cornea|iris)_[LR]$/], side: 1 },
  { id: 'breast', triangles: 24_000, parts: [/^(mammary_lobes|main_lactiferous_ducts|nipple|areola)_[LR]$/], side: -1 },
  { id: 'lungs', triangles: 24_000, parts: ['lungs'], side: -1 },
  { id: 'heart', triangles: 30_000, parts: ['cardiac_chamber'] },
  { id: 'liver', triangles: 20_000, parts: ['capsule_of_the_liver', 'liver_capsule'] },
  { id: 'kidneys', triangles: 14_000, parts: [/^kidney_capsule_[LR]$/, 'renal_pelvis_ureter'], side: 1 },
  { id: 'pancreas', triangles: 12_000, parts: ['pancreas'] },
  { id: 'bowel', triangles: 36_000, parts: ['small_intestine', 'colon'] },
  { id: 'bladder', triangles: 8_000, parts: ['urinary_bladder', 'urethra'] },
  { id: 'uterus', triangles: 16_000, parts: ['uterus', 'ovary', 'fallopian_tube'] },
  { id: 'prostate', triangles: 9_000, parts: [/_zone_of_prostate$/, /^(apex|base)_of_prostate$/, 'anterior_fibromuscular_stroma'] },
  { id: 'blood', triangles: 60_000, parts: [/^blood_vasculature_of_(?!eye)/], side: 1, height: 0.66 },
  { id: 'bones', triangles: 80_000, parts: ['vertebra', 'intervertebral_disk', 'pelvis', /^knee_joint_[LR]$/, 'sternum', 'manubrium'], side: -1, height: 0.35 },
];
/** Steps across a region's longest side. The skin is the whole body long. */
const GRID = { skin: 16_383, bones: 16_383, blood: 16_383 };
const DEFAULT_GRID = 8_191;

if (process.argv[2] === '--check') check();
else if (process.argv[2]) await build(process.argv[2]);
else {
  console.error('usage: build-body.mjs <folder with the two source files> | --check');
  process.exit(2);
}

async function build(folder) {
  const { MeshoptSimplifier } = await import(
    join(THREE, 'examples/jsm/libs/meshopt_simplifier.module.js')
  );
  await MeshoptSimplifier.ready;
  const bodies = {};
  for (const [body, source] of Object.entries(SOURCES)) {
    const file = readFileSync(join(folder, source.url.split('/').at(-1)));
    const sha256 = hash(file);
    if (source.sha256 && sha256 !== source.sha256) throw new Error(`${body}: not the pinned file`);
    const model = await readModel(file, source.prefix);
    const regions = REGIONS.map((region) => [region, model(region.parts)]).filter(
      ([, mesh]) => mesh.indices.length
    );
    const origin = standing(regions.find(([{ id }]) => id === 'skin')[1].positions);
    const chunks = [];
    let offset = 0;
    const parts = regions.map(([region, mesh]) => {
      const [indices] = MeshoptSimplifier.simplify(
        mesh.indices,
        mesh.positions,
        3,
        Math.min(region.triangles * 3, mesh.indices.length),
        0.01
      );
      const part = pack(region, mesh.positions, indices, origin);
      for (const name of ['positions', 'indices']) {
        chunks.push(part[name].bytes);
        part[name] = { offset, bytes: part[name].bytes.length, count: part[name].count };
        offset += part[name].bytes;
      }
      console.error(body, region.id, mesh.indices.length / 3, '->', part.indices.count / 3);
      return part;
    });
    const packed = gzipSync(Buffer.concat(chunks), { level: 9 });
    writeFileSync(join(ASSETS, `${body}.bin.gz`), packed);
    bodies[body] = { source: source.url, sourceSha256: sha256, sha256: hash(packed), parts };
    console.error(body, packed.length, 'bytes');
  }
  writeFileSync(
    join(ASSETS, 'bodies.json'),
    JSON.stringify({ version: 2, license: 'CC-BY-4.0', bodies }, null, 1) + '\n'
  );
  check();
}

/** Reads a binary glTF. Gives a function that joins the meshes of the named parts, in the world's metres. */
async function readModel(file, prefix) {
  const { Matrix4, Quaternion, Vector3 } = await import(join(THREE, 'build/three.module.js'));
  const jsonLength = file.readUInt32LE(12);
  const { nodes, meshes, accessors, bufferViews, scenes } = JSON.parse(
    file.subarray(20, 20 + jsonLength)
  );
  const binary = 20 + jsonLength + 8;
  const values = (index) => {
    const { bufferView, byteOffset = 0, componentType, count, type } = accessors[index];
    const view = bufferViews[bufferView];
    const [Type, size] = { 5121: [Uint8Array, 1], 5123: [Uint16Array, 2], 5125: [Uint32Array, 4], 5126: [Float32Array, 4] }[componentType];
    const width = type === 'VEC3' ? 3 : 1;
    if (view.byteStride && view.byteStride !== width * size) throw new Error('interleaved source');
    const start = binary + (view.byteOffset ?? 0) + byteOffset;
    return new Type(Uint8Array.from(file.subarray(start, start + count * width * size)).buffer);
  };
  const local = ({ matrix, translation, rotation, scale }) =>
    matrix
      ? new Matrix4().fromArray(matrix)
      : new Matrix4().compose(
          new Vector3(...(translation ?? [0, 0, 0])),
          new Quaternion(...(rotation ?? [0, 0, 0, 1])),
          new Vector3(...(scale ?? [1, 1, 1]))
        );
  return (names) => {
    const wanted = (name = '') =>
      names.some((part) => {
        const bare = name.startsWith(prefix) ? name.slice(prefix.length) : name;
        return typeof part === 'string' ? part === bare : part.test(bare);
      });
    const positions = [];
    const indices = [];
    const seen = new Map();
    const add = (mesh, world) => {
      for (const { attributes, indices: order, mode = 4 } of mesh.primitives) {
        if (mode !== 4) continue;
        const source = values(attributes.POSITION);
        const welded = new Uint32Array(source.length / 3);
        const point = new Vector3();
        for (let i = 0; i < welded.length; i++) {
          point.fromArray(source, i * 3).applyMatrix4(world);
          const key = point.toArray().map((v) => Math.round(v * 1e6)).join();
          let vertex = seen.get(key);
          if (vertex === undefined) {
            seen.set(key, (vertex = positions.length / 3));
            positions.push(point.x, point.y, point.z);
          }
          welded[i] = vertex;
        }
        const triangles = order === undefined ? welded.keys().toArray() : values(order);
        for (let i = 0; i < triangles.length; i += 3) {
          const [a, b, c] = [0, 1, 2].map((corner) => welded[triangles[i + corner]]);
          if (a !== b && b !== c && c !== a) indices.push(a, b, c);
        }
      }
    };
    const visit = (index, parent, inside) => {
      const node = nodes[index];
      const world = parent.clone().multiply(local(node));
      const within = inside || wanted(node.name);
      if (within && node.mesh !== undefined) add(meshes[node.mesh], world);
      for (const child of node.children ?? []) visit(child, world, within);
    };
    for (const root of scenes[0].nodes) visit(root, new Matrix4(), false);
    return { positions: Float32Array.from(positions), indices: Uint32Array.from(indices) };
  };
}

/** What to take off every position so that the body stands on 0, in the middle. */
function standing(skin) {
  const { minimum, maximum } = bounds(skin);
  return [(minimum[0] + maximum[0]) / 2, minimum[1], (minimum[2] + maximum[2]) / 2];
}

/** A region on its grid, with its vertices in the order the triangles use them, which keeps the differences small. */
function pack({ id, side, height }, positions, indices, origin) {
  const order = new Map();
  for (const vertex of indices) if (!order.has(vertex)) order.set(vertex, order.size);
  const used = Float32Array.from(
    [...order.keys()].flatMap((v) => [0, 1, 2].map((axis) => positions[v * 3 + axis] - origin[axis]))
  );
  const { minimum, maximum } = bounds(used);
  const step = Math.max(...maximum.map((v, axis) => v - minimum[axis])) / (GRID[id] ?? DEFAULT_GRID);
  const grid = Array.from(used, (v, i) => Math.round((v - minimum[i % 3]) / step));
  return {
    id,
    anchor: Array.from(anchor(used, side, height), (v) => +v.toFixed(3)),
    minimum: minimum.map((v) => +v.toFixed(6)),
    step: +step.toPrecision(8),
    positions: { bytes: deltas(grid, 3), count: grid.length },
    indices: { bytes: deltas(Array.from(indices, (v) => order.get(v)), 1), count: indices.length },
  };
}

/** Where the label's line ends: the front of the region, in its middle or where its description says. */
function anchor(positions, side = 0, height) {
  const { minimum, maximum } = bounds(positions);
  const level = height === undefined ? undefined : minimum[1] + height * (maximum[1] - minimum[1]);
  let points = [];
  for (let i = 0; i < positions.length; i += 3)
    if (!side || Math.sign(positions[i]) === side) points.push(positions.subarray(i, i + 3));
  if (level !== undefined) points = nearest(points, (p) => Math.abs(p[1] - level));
  const middle = [0, 1].map((axis) => points.reduce((sum, p) => sum + p[axis], 0) / points.length);
  return nearest(points, (p) => Math.hypot(p[0] - middle[0], p[1] - middle[1])).reduce(
    (front, p) => (p[2] > front[2] ? p : front)
  );
}

/** The two in a hundred points that are nearest. */
function nearest(points, distance) {
  return points.toSorted((a, b) => distance(a) - distance(b)).slice(0, Math.ceil(points.length / 50));
}

function bounds(positions) {
  const minimum = [Infinity, Infinity, Infinity];
  const maximum = [-Infinity, -Infinity, -Infinity];
  positions.forEach((v, i) => {
    minimum[i % 3] = Math.min(minimum[i % 3], v);
    maximum[i % 3] = Math.max(maximum[i % 3], v);
  });
  return { minimum, maximum };
}

/** Each value as its difference to the one `stride` before it: zigzag, in groups of seven bits. */
function deltas(values, stride) {
  const bytes = [];
  values.forEach((value, i) => {
    const difference = value - (values[i - stride] ?? 0);
    let rest = difference < 0 ? -difference * 2 - 1 : difference * 2;
    while (rest > 127) {
      bytes.push((rest & 127) | 128);
      rest >>= 7;
    }
    bytes.push(rest);
  });
  return Buffer.from(bytes);
}

function check() {
  const { version, license, bodies } = JSON.parse(readFileSync(join(ASSETS, 'bodies.json')));
  const expect = (condition, message) => {
    if (!condition) throw new Error(`bodies.json: ${message}`);
  };
  expect(version === 2 && license === 'CC-BY-4.0', 'unknown version or licence');
  for (const [body, source] of Object.entries(SOURCES)) {
    const { parts, sha256, sourceSha256, source: url } = bodies[body];
    const packed = readFileSync(join(ASSETS, `${body}.bin.gz`));
    expect(hash(packed) === sha256, `${body}.bin.gz isn't the file it describes`);
    expect(url === source.url && sourceSha256 === source.sha256, `${body}: another source`);
    const binary = gunzipSync(packed);
    let end = 0;
    for (const { id, anchor, minimum, positions, indices } of parts) {
      expect(anchor.length === 3 && minimum.length === 3, `${body} ${id}: no place`);
      expect(positions.offset === end && indices.offset === end + positions.bytes, `${body} ${id}: gap`);
      end = indices.offset + indices.bytes;
      const read = ({ offset, bytes, count }, stride) => {
        const values = restore(binary.subarray(offset, offset + bytes), stride);
        expect(values.length === count, `${body} ${id}: ${values.length} values, not ${count}`);
        return values;
      };
      const vertices = read(positions, 3).length / 3;
      expect(read(indices, 1).every((v) => v >= 0 && v < vertices), `${body} ${id}: no such vertex`);
    }
    expect(end === binary.length, `${body}: data that no part uses`);
  }
}

function restore(bytes, stride) {
  const values = [];
  let value = 0;
  let shift = 0;
  for (const byte of bytes) {
    value |= (byte & 127) << shift;
    shift += 7;
    if (byte & 128) continue;
    values.push((values[values.length - stride] ?? 0) + (value & 1 ? -(value + 1) / 2 : value / 2));
    value = shift = 0;
  }
  return values;
}

function hash(bytes) {
  return createHash('sha256').update(bytes).digest('hex');
}

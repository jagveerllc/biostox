import * as THREE from 'three';
import { pickPart } from './model-picking';

describe('Model picking', () => {
  it('lets scenery and walls occlude targets, while ignoring hidden groups and guide lines', () => {
    const root = new THREE.Group();
    const target = new THREE.Group();
    target.userData['part'] = 'lab-sequencing';
    const geometry = new THREE.BoxGeometry(1, 1, 1);
    const material = new THREE.MeshStandardMaterial();
    const instrument = new THREE.Mesh(geometry, material);
    instrument.position.z = -3;
    target.add(instrument);
    const context = new THREE.Group();
    context.add(new THREE.Mesh(geometry, material));
    const guideGeometry = new THREE.BufferGeometry().setFromPoints([
      new THREE.Vector3(-1, 0, 2),
      new THREE.Vector3(1, 0, 2),
    ]);
    const guideMaterial = new THREE.LineBasicMaterial();
    root.add(target, context, new THREE.Line(guideGeometry, guideMaterial));
    root.updateMatrixWorld(true);
    const ray = new THREE.Raycaster(new THREE.Vector3(0, 0, 5), new THREE.Vector3(0, 0, -1));
    expect(pickPart(root, ray)).toBeNull();
    context.visible = false;
    expect(pickPart(root, ray)).toBe('lab-sequencing');
    target.visible = false;
    expect(pickPart(root, ray)).toBeNull();
    geometry.dispose();
    material.dispose();
    guideGeometry.dispose();
    guideMaterial.dispose();
  });

  it('reaches the organ inside a see-through part, which is still picked on its own', () => {
    const geometry = new THREE.BoxGeometry(1, 1, 1);
    const material = new THREE.MeshStandardMaterial();
    const [skin, heart] = ['skin', 'heart'].map((id) => {
      const mesh = new THREE.Mesh(geometry, material);
      mesh.userData['part'] = id;
      return mesh;
    });
    skin.scale.setScalar(3);
    const root = new THREE.Group().add(skin, heart);
    root.updateMatrixWorld(true);
    const ray = new THREE.Raycaster(new THREE.Vector3(0, 0, 5), new THREE.Vector3(0, 0, -1));
    expect(pickPart(root, ray, 'skin')).toBe('heart');
    expect(pickPart(root, ray)).toBe('skin');
    heart.visible = false;
    expect(pickPart(root, ray, 'skin')).toBe('skin');
    geometry.dispose();
    material.dispose();
  });
});

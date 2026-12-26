import { Vector3 } from 'three';

/** Matches Three SphereGeometry UVs and the local equirectangular Natural Earth texture. */
export function globePosition(latitude: number, longitude: number, radius = 1): Vector3 {
  const lat = (latitude * Math.PI) / 180;
  const lon = (longitude * Math.PI) / 180;
  return new Vector3(
    radius * Math.cos(lat) * Math.cos(lon),
    radius * Math.sin(lat),
    -radius * Math.cos(lat) * Math.sin(lon)
  );
}

export function globeCoordinates(position: Vector3): { latitude: number; longitude: number } {
  const unit = position.clone().normalize();
  return {
    latitude: (Math.asin(Math.max(-1, Math.min(1, unit.y))) * 180) / Math.PI,
    longitude: (Math.atan2(-unit.z, unit.x) * 180) / Math.PI,
  };
}

import { BODY } from '../body/body.lens';
import { CELL } from '../cell-3d/cell.lens';
import { SYSTEMS } from '../systems-3d/systems.lenses';
import type { ModelLens, ModelLensId } from './model.types';

export const MODEL_LENSES: Record<ModelLensId, ModelLens> = { body: BODY, cell: CELL, ...SYSTEMS };

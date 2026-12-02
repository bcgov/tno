import { IAuditColumnsModel } from './IAuditColumnsModel';

/** A capture device that streams live audio. */
export interface ILiveSourceModel extends IAuditColumnsModel {
  id: number;
  name: string;
  description: string;
  isEnabled: boolean;
  sortOrder: number;
  /** The language spoken (e.g. en-CA). */
  language: string;
  /** When the device last delivered audio. */
  lastAudioOn?: string;
}

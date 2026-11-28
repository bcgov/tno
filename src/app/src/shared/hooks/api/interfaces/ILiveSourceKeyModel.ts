import { ILiveSourceModel } from './ILiveSourceModel';

/** A live source with its new ingest key; the key is only returned once. */
export interface ILiveSourceKeyModel {
  source: ILiveSourceModel;
  ingestKey: string;
}

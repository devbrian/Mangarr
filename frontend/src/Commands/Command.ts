import ModelBase from 'App/ModelBase';
import { InteractiveImportCommandOptions } from 'InteractiveImport/InteractiveImport';

export type CommandStatus =
  | 'queued'
  | 'started'
  | 'completed'
  | 'failed'
  | 'aborted'
  | 'cancelled'
  | 'orphaned';

export type CommandResult = 'unknown' | 'successful' | 'unsuccessful';
export type CommandPriority = 'low' | 'normal' | 'high';

// Base command body with common properties
export interface BaseCommandBody {
  sendUpdatesToClient: boolean;
  updateScheduledTask: boolean;
  completionMessage: string;
  requiresDiskAccess: boolean;
  isExclusive: boolean;
  isLongRunning: boolean;
  name: string;
  lastExecutionTime: string;
  lastStartTime: string;
  trigger: string;
  suppressMessages: boolean;
}

// Specific command body interfaces
export interface SeriesCommandBody extends BaseCommandBody {
  seriesId: number;
}

export interface MultipleSeriesCommandBody extends BaseCommandBody {
  seriesIds: number[];
}

export interface MangaCommandBody extends BaseCommandBody {
  mangaId: number;
}

export interface MultipleMangaCommandBody extends BaseCommandBody {
  mangaIds: number[];
}

export interface SeasonCommandBody extends BaseCommandBody {
  seriesId: number;
  seasonNumber: number;
}

export interface EpisodeCommandBody extends BaseCommandBody {
  episodeIds: number[];
}

export interface SeriesEpisodeCommandBody extends BaseCommandBody {
  seriesId: number;
  episodeIds: number[];
}

export interface RenameFilesCommandBody extends BaseCommandBody {
  seriesId: number;
  files: number[];
}

export interface MoveSeriesCommandBody extends BaseCommandBody {
  seriesId: number;
  destinationPath: string;
}

export interface ManualImportCommandBody extends BaseCommandBody {
  files: Array<{
    path: string;
    seriesId: number;
    episodeIds: number[];
    quality: Record<string, unknown>;
    language: Record<string, unknown>;
    releaseGroup?: string;
  }>;
}

export type CommandBody =
  | SeriesCommandBody
  | MultipleSeriesCommandBody
  | MangaCommandBody
  | MultipleMangaCommandBody
  | SeasonCommandBody
  | EpisodeCommandBody
  | SeriesEpisodeCommandBody
  | RenameFilesCommandBody
  | MoveSeriesCommandBody
  | ManualImportCommandBody
  | BaseCommandBody;

// Simplified interface for creating new commands
export interface NewCommandBody {
  name: string;
  priority?: CommandPriority;
  seriesId?: number;
  seriesIds?: number[];
  mangaId?: number;
  mangaIds?: number[];
  seasonNumber?: number;
  episodeIds?: number[];
  files?: number[] | InteractiveImportCommandOptions[];
  destinationPath?: string;
  [key: string]: string | number | boolean | number[] | object | undefined;
}

export interface CommandBodyMap {
  RefreshSeries: SeriesCommandBody | MultipleSeriesCommandBody;
  SeriesSearch: SeriesCommandBody;
  RefreshManga: MangaCommandBody | MultipleMangaCommandBody;
  MangaSearch: MangaCommandBody | MultipleMangaCommandBody;
  SeasonSearch: SeasonCommandBody;
  EpisodeSearch: EpisodeCommandBody | SeriesEpisodeCommandBody;
  MissingEpisodeSearch: BaseCommandBody;
  CutoffUnmetEpisodeSearch: BaseCommandBody;
  RenameFiles: RenameFilesCommandBody;
  RenameSeries: MultipleSeriesCommandBody;
  MoveSeries: MoveSeriesCommandBody;
  ManualImport: ManualImportCommandBody;
  DownloadedEpisodesScan: SeriesCommandBody | BaseCommandBody;
  MangaRssSync: BaseCommandBody;
  ApplicationUpdate: BaseCommandBody;
  Backup: BaseCommandBody;
  ClearBlocklist: BaseCommandBody;
  ClearLog: BaseCommandBody;
  DeleteLogFiles: BaseCommandBody;
  DeleteUpdateLogFiles: BaseCommandBody;
  RefreshMonitoredMangaDownloads: BaseCommandBody;
  ResetApiKey: BaseCommandBody;
  ResetQualityDefinitions: BaseCommandBody;
}

export type CommandBodyForName<T extends keyof CommandBodyMap> =
  CommandBodyMap[T];

interface Command extends ModelBase {
  name: string;
  commandName: string;
  message: string;
  body: CommandBody;
  priority: CommandPriority;
  status: CommandStatus;
  result: CommandResult;
  queued: string;
  started: string;
  ended: string;
  duration: string;
  trigger: string;
  stateChangeTime: string;
  sendUpdatesToClient: boolean;
  updateScheduledTask: boolean;
  lastExecutionTime: string;
}

export default Command;

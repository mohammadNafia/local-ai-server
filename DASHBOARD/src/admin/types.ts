export type Job = {
  id: string;
  status: 'queued' | 'downloading' | 'verifying' | 'completed' | 'failed' | 'cancelled' | 'paused';
  doneBytes: number;
  totalBytes: number;
  bytesPerSecond: number | null;
  errorCode: string | null;
  errorMessage: string | null;
  startedAt: string;
  finishedAt: string | null;
  isActive: boolean;
};

export type RuntimeState = 'notInstalled' | 'stopped' | 'starting' | 'ready' | 'error';

export type RuntimeStatus = {
  state: RuntimeState;
  engine: string;
  engineVersion: string | null;
  engineInstalled: boolean;
  loadedModelId: string | null;
  accelerator: string | null;
  acceleratorDevice: string | null;
  lastError: string | null;
  restarts: number;
  lastLoadMs: number | null;
  processId: number | null;
  processMemoryBytes: number | null;
  loopbackPort: number | null;
};

export type Gpu = { name: string; vendor: string; vramBytes: number | null; isIntegrated: boolean };
export type Hardware = {
  operatingSystem: string;
  architecture: string;
  cpuName: string;
  logicalCores: number;
  totalRamBytes: number;
  availableRamBytes: number;
  diskFreeBytes: number | null;
  avx: boolean;
  avx2: boolean;
  avx512: boolean;
  gpus: Gpu[];
};

export type UsageBreakdown = { key: string; requests: number; completionTokens: number; avgTotalMs: number | null };
export type UsageSummary = {
  requests: number;
  errors: number;
  cancelled: number;
  promptTokens: number;
  completionTokens: number;
  avgFirstTokenMs: number | null;
  avgTotalMs: number | null;
  avgTokensPerSecond: number | null;
  avgQueuedMs: number | null;
  p95TotalMs: number | null;
  byModel: UsageBreakdown[];
  byDevice: UsageBreakdown[];
  hourly: { start: string; requests: number; completionTokens: number }[];
};

export type OverviewData = {
  serverName: string;
  version: string;
  online: boolean;
  startedAt: string;
  uptimeSeconds: number;
  activeModelId: string | null;
  runtime: RuntimeStatus;
  runtimeDesired: boolean;
  queue: { running: number; waiting: number; maxConcurrent: number };
  activeDevices: number;
  totalDevices: number;
  requestsSinceStart: number;
  today: UsageSummary;
  system: {
    cpuPercent: number | null;
    totalRamBytes: number;
    availableRamBytes: number;
    gpus: { name: string; utilizationPercent: number | null; memoryUsedBytes: number | null; memoryTotalBytes: number | null }[];
  };
  hardware: Hardware;
  urls: string[];
  discoveryHost: string | null;
  engineJob: Job | null;
};

export type ModelDef = {
  id: string;
  tier: 'fast' | 'balanced' | 'bestQuality';
  displayName: string;
  description: string;
  fileName: string;
  downloadUrl: string;
  sha256: string;
  sizeBytes: number;
  minRamBytes: number;
  recommendedRamBytes: number;
  contextLength: number;
  family: string;
  parameters: string;
  quantization: string;
  license: string;
  details: ModelDetails;
  origin: 'catalog' | 'huggingface' | 'local' | 'ollama' | 'lmstudio';
  localPath: string | null;
  isExternal: boolean;
};

export type ModelText = { displayName: string | null; description: string | null; strengths: string[]; limitations: string[] };
export type ModelDetails = {
  provider: string;
  uses: string[];
  arabic: 'yes' | 'limited' | 'no' | null;
  sourceUrl: string | null;
  text: Record<string, ModelText>;
  estimated: boolean;
};

export type Suitability = 'good' | 'possible' | 'tooLarge';
/** basis: gpu = fits in video memory, cpu = system memory, cpuNoAvx2 = system memory on a processor without AVX2 (slow). */
export type Fit = {
  modelId: string;
  suitability: Suitability;
  runsOnGpu: boolean;
  reason: string;
  neededBytes: number;
  availableBytes: number;
  basis: 'gpu' | 'cpu' | 'cpuNoAvx2';
};

export type ModelView = {
  model: ModelDef;
  state: 'notInstalled' | 'partial' | 'installed' | 'corrupt';
  partialBytes: number;
  active: boolean;
  loaded: boolean;
  job: Job | null;
  fit: Fit | null;
};

export type ModelsResponse = {
  models: ModelView[];
  recommendedModelId: string | null;
  hardwareClass: string;
  notes: string[];
  engine: Job | null;
  freeDiskBytes: number | null;
  modelsDirectory: string;
  headroomBytes: number;
  catalogUpdatedAt: string | null;
  sources: SourceStatus;
};

export type SourceCheck = {
  modelId: string;
  repoId: string | null;
  available: boolean;
  error: string | null;
  downloads: number | null;
  likes: number | null;
  repoLastModified: string | null;
  newerRevision: boolean;
};
export type SourceStatus = { catalogUpdatedAt: string | null; checkedAt: string | null; checks: SourceCheck[] };

export type UseCaseChoice = {
  modelId: string;
  suitability: Suitability;
  runsOnGpu: boolean;
  sizeBytes: number;
  neededBytes: number;
  availableBytes: number;
  basis: Fit['basis'];
};
export type UseCaseRecommendation = { useCase: string; installed: UseCaseChoice | null; download: UseCaseChoice | null; downloadIsUpgrade: boolean };
export type HardwareBasis = {
  source: 'detected' | 'manual';
  totalRamBytes: number;
  vramBytes: number | null;
  gpuName: string | null;
  avx2: boolean;
  gpuDetectionAvailable: boolean;
};
export type RecommendationsResponse = {
  view: { hardware: HardwareBasis; generalModelId: string | null; useCases: UseCaseRecommendation[]; fits: Fit[] };
  profile: Hardware;
  freeDiskBytes: number | null;
};

export type LocalModel = {
  key: string;
  name: string;
  runtime: 'ollama' | 'lmstudio' | 'folder';
  path: string | null;
  sizeBytes: number | null;
  family: string | null;
  parameters: string | null;
  quantization: string | null;
  readyInRuntime: boolean;
  usableHere: boolean;
  sha256: string | null;
  registeredModelId: string | null;
};
export type LocalSource = {
  id: string;
  kind: 'ollama' | 'lmstudio' | 'folder';
  location: string | null;
  installed: boolean;
  running: boolean;
  modelCount: number;
  error: 'NOT_FOUND' | 'PERMISSION_DENIED' | 'UNREADABLE' | null;
};
export type LocalModelsResponse = { scan: { scannedAt: string; sources: LocalSource[]; models: LocalModel[] }; folders: string[] };

export type HubRepo = { id: string; author: string; downloads: number; likes: number; lastModified: string | null; license: string | null; pipelineTag: string | null };
export type HubFile = { fileName: string; sizeBytes: number; sha256: string; quantization: string };
export type HubRepoFiles = { repoId: string; revision: string; license: string | null; files: HubFile[] };

export type DeviceDto = {
  id: string;
  displayName: string;
  platform: string;
  status: 'active' | 'revoked';
  createdAt: string;
  lastSeenAt: string | null;
  revokedAt: string | null;
  lastAddress: string | null;
};

export const runtimeTone: Record<RuntimeState, string> = {
  notInstalled: '',
  stopped: '',
  starting: 'warn',
  ready: 'ok',
  error: 'err',
};

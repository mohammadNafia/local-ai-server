export type Job = {
  id: string;
  status: 'queued' | 'downloading' | 'verifying' | 'completed' | 'failed' | 'cancelled';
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
};

export type ModelView = {
  model: ModelDef;
  state: 'notInstalled' | 'partial' | 'installed' | 'corrupt';
  partialBytes: number;
  active: boolean;
  loaded: boolean;
  job: Job | null;
  fit: { modelId: string; suitability: 'good' | 'possible' | 'tooLarge'; runsOnGpu: boolean; reason: string } | null;
};

export type ModelsResponse = {
  models: ModelView[];
  recommendedModelId: string | null;
  hardwareClass: string;
  notes: string[];
  engine: Job | null;
  freeDiskBytes: number | null;
  modelsDirectory: string;
};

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

export const runtimeLabel: Record<RuntimeState, string> = {
  notInstalled: 'Engine not installed',
  stopped: 'Stopped',
  starting: 'Starting…',
  ready: 'Running',
  error: 'Error',
};

export const runtimeTone: Record<RuntimeState, string> = {
  notInstalled: '',
  stopped: '',
  starting: 'warn',
  ready: 'ok',
  error: 'err',
};

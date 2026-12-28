export interface HealthResponse {
  status: string;
  service: string;
}

export interface VersionResponse {
  service: string;
  version: string;
  commit: string;
  environment: string;
}

export interface AdminApp {
  id: string;
  key: string;
  name: string;
  status: string;
}

export interface AdminTenantApp {
  appId: string;
  appKey: string;
  appName: string;
  externalTenantRef: string;
  status: string;
  createdAt: string;
  updatedAt: string;
}

export interface AdminTenant {
  id: string;
  name: string;
  status: string;
  planCode: string | null;
  createdAt: string;
  updatedAt: string;
  apps: AdminTenantApp[];
}

export interface AdminTenantFeature {
  featureKey: string;
  featureName: string;
  appKey: string;
  appName: string;
  defaultEnabled: boolean;
  planEntitled: boolean;
  tenantEntitlementStatus: string | null;
  tenantEntitlementEffectiveFrom: string | null;
  tenantEntitlementExpiresAt: string | null;
  tenantFlagEnabled: boolean | null;
  tenantFlagEffectiveFrom: string | null;
  tenantFlagExpiresAt: string | null;
  killSwitchKeys: string[];
  killSwitchActive: boolean;
  allowed: boolean;
  reason: string;
  source: string;
}

export interface AdminTenantFeatures {
  tenantId: string;
  tenantName: string;
  tenantStatus: string;
  planCode: string | null;
  features: AdminTenantFeature[];
}

export interface AdminAuditChange {
  id: string;
  tenantId: string | null;
  tenantName: string | null;
  appId: string | null;
  appKey: string | null;
  capabilityKey: string | null;
  changeType: string;
  actorSubject: string | null;
  actorUserId: string | null;
  beforeState: unknown;
  afterState: unknown;
  reason: string | null;
  correlationId: string | null;
  occurredAt: string;
}

export interface AuditFilters {
  tenantId?: string;
  correlationId?: string;
  occurredAfter?: string;
  occurredBefore?: string;
  cursorId?: string;
  appKey?: string;
  limit?: number;
}

export interface ApiResult<T> {
  data: T;
  correlationId: string | null;
  replayed: boolean;
}

export interface AdminPlan {
  code: string;
  name: string;
  status: string;
}

export interface AdminFeatureDefinition {
  key: string;
  appKey: string;
  name: string;
  description: string | null;
  defaultEnabled: boolean;
}

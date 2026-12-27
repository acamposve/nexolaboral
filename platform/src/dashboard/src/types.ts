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

export interface ApiResult<T> {
  data: T;
  correlationId: string | null;
}

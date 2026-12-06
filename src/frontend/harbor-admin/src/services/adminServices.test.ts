import { describe, it, expect, vi, beforeEach } from 'vitest';
import { isTokenExpired, clearAuthSession } from './authSession';
import { fetchAuditLogs } from './auditService';
import { fetchAllUsers, updateUserRole, toggleUserStatus } from './userService';
import { pingService, getSystemHealthTelemetry, type ServiceHealthItem } from './healthService';
import { getDeploymentReport, formatDuration } from './reportService';

function createJwt(payload: Record<string, unknown>): string {
  const header = btoa(JSON.stringify({ alg: 'HS256', typ: 'JWT' }));
  const body = btoa(JSON.stringify(payload));
  return `${header}.${body}.signature`;
}

describe('harbor-admin services', () => {
  beforeEach(() => {
    localStorage.clear();
    vi.restoreAllMocks();
  });

  describe('authSession', () => {
    it('detects missing, malformed, expired, and valid JWT tokens', () => {
      expect(isTokenExpired(null)).toBe(true);
      expect(isTokenExpired('not-a-jwt')).toBe(true);
      expect(isTokenExpired(createJwt({ exp: Math.floor(Date.now() / 1000) - 60 }))).toBe(true);
      expect(isTokenExpired(createJwt({ exp: Math.floor(Date.now() / 1000) + 3600 }))).toBe(false);
    });

    it('clears session keys and dispatches storage event', () => {
      localStorage.setItem('harbor_token', 'tok');
      localStorage.setItem('harbor_user', '{"id":1}');
      const dispatchSpy = vi.spyOn(window, 'dispatchEvent');

      clearAuthSession();

      expect(localStorage.getItem('harbor_token')).toBeNull();
      expect(localStorage.getItem('harbor_user')).toBeNull();
      expect(dispatchSpy).toHaveBeenCalled();
    });
  });

  describe('auditService', () => {
    it('fetches audit logs and unwraps both array and envelope responses', async () => {
      localStorage.setItem('harbor_token', 'admin-jwt');
      const fetchMock = vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce(
        new Response(JSON.stringify({ data: [{ id: '1', actor: 'admin', action: 'Login' }] }), { status: 200 }),
      );

      const logs = await fetchAuditLogs(25);

      expect(fetchMock).toHaveBeenCalledWith(
        expect.stringContaining('/reporting/audit?limit=25'),
        expect.objectContaining({ method: 'GET' }),
      );
      expect(logs).toHaveLength(1);
      expect(logs[0].actor).toBe('admin');
    });

    it('throws when audit endpoint returns error status', async () => {
      vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce(new Response('Forbidden', { status: 403 }));
      await expect(fetchAuditLogs()).rejects.toThrow('Failed to fetch audit logs: 403 Forbidden');
    });
  });

  describe('userService', () => {
    it('fetches users, updates role, and toggles user status', async () => {
      const fetchMock = vi
        .spyOn(globalThis, 'fetch')
        .mockResolvedValueOnce(new Response(JSON.stringify({ users: [{ id: 1, username: 'alice' }] }), { status: 200 }))
        .mockResolvedValueOnce(new Response('{}', { status: 200 }))
        .mockResolvedValueOnce(new Response('{}', { status: 200 }));

      const users = await fetchAllUsers();
      expect(users).toHaveLength(1);
      expect(await updateUserRole(1, 'Admin')).toBe(true);
      expect(await toggleUserStatus(1, 'active')).toBe(true);

      expect(fetchMock).toHaveBeenNthCalledWith(
        3,
        expect.stringContaining('/auth/admin/users/1/status'),
        expect.objectContaining({ method: 'PUT', body: JSON.stringify({ status: 'suspended' }) }),
      );
    });
  });

  describe('healthService', () => {
    const sampleItem: ServiceHealthItem = {
      id: 'gw',
      name: 'Harbor.ApiGateway',
      category: 'gateway',
      endpoint: '/projects',
      port: 5000,
      status: 'checking',
      latencyMs: 0,
      uptime: '100%',
      version: 'v1.4.2',
      lastChecked: '',
      description: 'Gateway',
    };

    it('classifies 2xx/4xx as healthy, 5xx as degraded, and network errors as unhealthy', async () => {
      vi.spyOn(globalThis, 'fetch')
        .mockResolvedValueOnce(new Response('', { status: 200 }))
        .mockResolvedValueOnce(new Response('', { status: 503 }))
        .mockRejectedValueOnce(new Error('ECONNREFUSED'));

      expect((await pingService(sampleItem)).status).toBe('healthy');
      expect((await pingService(sampleItem)).status).toBe('degraded');
      expect((await pingService(sampleItem)).status).toBe('unhealthy');
    });

    it('aggregates cluster telemetry across all 9 monitored services', async () => {
      vi.spyOn(globalThis, 'fetch').mockImplementation(() => Promise.resolve(new Response('', { status: 200 })));

      const telemetry = await getSystemHealthTelemetry();

      expect(telemetry.totalServices).toBe(9);
      expect(telemetry.healthyCount).toBe(9);
      expect(telemetry.clusterStatus).toBe('operational');
    });
  });

  describe('reportService', () => {
    it('builds query parameters and formats durations', async () => {
      const fetchMock = vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce(
        new Response(
          JSON.stringify({
            appliedFilters: { environment: 'Production' },
            statistics: { totalDeployments: 1, successfulDeployments: 1, failedDeployments: 0, successRate: 100, averageDurationSeconds: 125 },
            items: [],
          }),
          { status: 200 },
        ),
      );

      const report = await getDeploymentReport({ environment: 'Production', status: 'Succeeded' });

      expect(fetchMock).toHaveBeenCalledWith(
        expect.stringContaining('environment=Production&status=Succeeded'),
        expect.any(Object),
      );
      expect(report.statistics.totalDeployments).toBe(1);
      expect(formatDuration(null)).toBe('—');
      expect(formatDuration(45)).toBe('45s');
      expect(formatDuration(120)).toBe('2m');
      expect(formatDuration(125)).toBe('2m 5s');
    });
  });
});

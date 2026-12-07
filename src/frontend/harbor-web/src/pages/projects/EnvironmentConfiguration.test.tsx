import { render, screen, fireEvent, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { vi, describe, it, expect, beforeEach } from 'vitest';
import EnvironmentConfiguration from './EnvironmentConfiguration';
import * as environmentService from '../../services/environmentService';

vi.mock('../../services/environmentService', async () => {
  const actual = await vi.importActual<typeof import('../../services/environmentService')>(
    '../../services/environmentService',
  );
  return {
    ...actual,
    getEnvironments: vi.fn(),
    getEnvironmentConfiguration: vi.fn(),
    saveEnvironmentConfiguration: vi.fn(),
  };
});

function renderPage() {
  return render(
    <MemoryRouter initialEntries={['/projects/10/environments/5/configure']}>
      <Routes>
        <Route
          path="/projects/:id/environments/:environmentId/configure"
          element={<EnvironmentConfiguration />}
        />
      </Routes>
    </MemoryRouter>,
  );
}

describe('EnvironmentConfiguration', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(environmentService.getEnvironments).mockResolvedValue([
      {
        id: 5,
        projectId: 10,
        name: 'Staging',
        type: 'Staging',
        isActive: true,
        createdAt: '2026-03-01T00:00:00Z',
      },
    ]);
    vi.mocked(environmentService.getEnvironmentConfiguration).mockResolvedValue({
      environmentId: 5,
      deploymentUrl: 'https://staging.harbor.local',
      provider: 'AWS',
      configuration: [{ key: 'REGION', value: 'us-east-1' }],
      secureValues: [{ key: 'API_KEY', isSet: true }],
    });
  });

  it('loads and renders deployment info, config rows, and masked secure values', async () => {
    renderPage();

    expect(await screen.findByRole('heading', { name: 'Staging' })).toBeInTheDocument();
    expect(screen.getByDisplayValue('https://staging.harbor.local')).toBeInTheDocument();
    expect(screen.getByDisplayValue('AWS')).toBeInTheDocument();
    expect(screen.getByDisplayValue('REGION')).toBeInTheDocument();
    expect(screen.getByDisplayValue('us-east-1')).toBeInTheDocument();

    const secretKeyInput = screen.getByDisplayValue('API_KEY');
    expect(secretKeyInput).toBeDisabled();
    expect(screen.getByPlaceholderText('Set · leave blank to keep')).toHaveAttribute('type', 'password');
  });

  it('rejects non-http deployment URLs with inline validation error', async () => {
    renderPage();
    await screen.findByRole('heading', { name: 'Staging' });

    const urlInput = screen.getByPlaceholderText('https://api.staging.example.com');
    fireEvent.change(urlInput, { target: { value: 'ftp://invalid.example.com' } });
    fireEvent.submit(urlInput.closest('form')!);

    expect(await screen.findByTestId('configuration-error')).toHaveTextContent(
      'Deployment URL must be a valid http(s) URL.',
    );
    expect(environmentService.saveEnvironmentConfiguration).not.toHaveBeenCalled();
  });

  it('rejects duplicate keys across configuration and secure values', async () => {
    renderPage();
    await screen.findByRole('heading', { name: 'Staging' });

    const regionInput = screen.getByDisplayValue('REGION');
    fireEvent.change(regionInput, { target: { value: 'API_KEY' } });
    fireEvent.submit(regionInput.closest('form')!);

    expect(await screen.findByTestId('configuration-error')).toHaveTextContent(
      'Configuration and secure value keys must be unique.',
    );
    expect(environmentService.saveEnvironmentConfiguration).not.toHaveBeenCalled();
  });

  it('saves configuration and keeps blank set secure values unchanged', async () => {
    vi.mocked(environmentService.saveEnvironmentConfiguration).mockResolvedValue({
      environmentId: 5,
      deploymentUrl: 'https://staging.harbor.local',
      provider: 'Azure',
      configuration: [{ key: 'REGION', value: 'us-east-1' }],
      secureValues: [{ key: 'API_KEY', isSet: true }],
    });

    renderPage();
    await screen.findByRole('heading', { name: 'Staging' });

    const providerInput = screen.getByDisplayValue('AWS');
    fireEvent.change(providerInput, { target: { value: 'Azure' } });
    fireEvent.submit(providerInput.closest('form')!);

    await waitFor(() => {
      expect(environmentService.saveEnvironmentConfiguration).toHaveBeenCalledWith('10', 5, {
        deploymentUrl: 'https://staging.harbor.local',
        provider: 'Azure',
        configuration: [{ key: 'REGION', value: 'us-east-1' }],
        secureValues: [{ key: 'API_KEY', value: undefined }],
      });
    });

    const notice = await screen.findByTestId('configuration-notice');
    expect(notice).toHaveTextContent('Configuration saved.');
    expect(notice).toHaveAttribute('data-save-count', '1');
  });
});

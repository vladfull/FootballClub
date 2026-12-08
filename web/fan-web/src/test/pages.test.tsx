import { render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { vi } from 'vitest';
import '../i18n';
import { Matches } from '../pages/Matches';

vi.mock('../api', async (orig) => ({
  ...(await orig<typeof import('../api')>()),
  api: vi.fn(async () => [{ id: 'e1', matchId: 'm1', competition: 'УПЛ', opponent: 'Ворскла', kickoffAt: '2026-12-20T15:00:00Z', status: 'Open', saleLimit: 100, minPrice: 300 }]),
}));

describe('Матчі (FR-15)', () => {
  it('показує матчі без входу', async () => {
    render(<QueryClientProvider client={new QueryClient()}><MemoryRouter><Matches /></MemoryRouter></QueryClientProvider>);
    expect(await screen.findByText('Ворскла')).toBeTruthy();
  });
});

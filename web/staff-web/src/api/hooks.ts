import { useQuery } from '@tanstack/react-query';
import { api } from './client';
import type { Team } from './types';

/** Довідник команд (кешується). */
export function useTeams() {
  return useQuery({ queryKey: ['teams'], queryFn: () => api<Team[]>('/api/v1/teams'), staleTime: 60_000 });
}

/** Назва команди за ідентифікатором. */
export function teamName(teams: Team[] | undefined, id: string): string {
  return teams?.find((t) => t.id === id)?.name ?? id.slice(0, 8);
}

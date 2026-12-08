/**
 * Команда, яку показати першою: перша з призначених користувачу (claim `team`),
 * а якщо призначень немає — перша в довіднику.
 */
export function defaultTeamId(teams: { id: string }[], claim: unknown): string {
  const own = (Array.isArray(claim) ? claim : claim ? [claim] : []).map((x) => String(x).toLowerCase());
  return (teams.find((t) => own.includes(t.id.toLowerCase())) ?? teams[0])?.id ?? '';
}

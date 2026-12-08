/** Ролі персоналу (збігаються з `Roles` у BuildingBlocks.Web). */
export type Role =
  | 'Admin' | 'Coach' | 'Medical' | 'SportsScience' | 'Scout' | 'SportingDirector' | 'Legal'
  | 'HR' | 'TicketManager' | 'Marketing' | 'Finance' | 'Executive' | 'Player';

/** Розділ кабінету та ролі, яким він доступний. Порожній список = усім автентифікованим. */
export interface Section {
  /** Ключ маршруту та локалізації `nav.<key>`. */
  key: string;
  roles: Role[];
}

/** Усі ролі персоналу; вболівальник (`Fan`) сюди не входить. */
export const staffRoles: Role[] = [
  'Admin', 'Coach', 'Medical', 'SportsScience', 'Scout', 'SportingDirector', 'Legal',
  'HR', 'TicketManager', 'Marketing', 'Finance', 'Executive', 'Player',
];

/** Чи є обліковий запис лише вболівальницьким: кабінет персоналу йому не призначений. */
export function isFanOnly(userRoles: string[]): boolean {
  return userRoles.includes('Fan') && !staffRoles.some((r) => userRoles.includes(r));
}

/** Навігація за ролями. Деталізація доступу — на боці API. */
export const sections: Section[] = [
  { key: 'home', roles: [] },
  { key: 'team', roles: ['Admin', 'Coach', 'Medical', 'SportsScience', 'SportingDirector', 'Legal', 'HR', 'Finance'] },
  { key: 'matches', roles: staffRoles },
  { key: 'training', roles: ['Admin', 'Coach', 'SportsScience', 'Medical', 'SportingDirector'] },
  { key: 'medical', roles: ['Medical'] },
  { key: 'scouting', roles: ['Scout', 'SportingDirector', 'Coach', 'SportsScience', 'Legal'] },
  { key: 'contracts', roles: ['SportingDirector', 'Legal', 'HR', 'Finance', 'Executive'] },
  { key: 'tickets', roles: ['TicketManager', 'Marketing', 'Finance', 'Executive'] },
  { key: 'analytics', roles: ['Admin', 'Coach', 'Medical', 'SportsScience', 'SportingDirector', 'Legal', 'Finance', 'Executive', 'Marketing', 'TicketManager'] },
  { key: 'finance', roles: ['Finance'] },
  { key: 'admin', roles: ['Admin'] },
];

/** Нормалізує claim `role` (рядок або масив) у масив. */
export function toRoles(claim: unknown): string[] {
  if (Array.isArray(claim)) return claim.map(String);
  return claim ? [String(claim)] : [];
}

/** Повертає розділи, доступні вказаним ролям. */
export function visibleSections(userRoles: string[]): Section[] {
  return sections.filter((s) => s.roles.length === 0 || s.roles.some((r) => userRoles.includes(r)));
}

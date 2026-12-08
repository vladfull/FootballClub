/** Сторінка результатів. */
export interface Paged<T> { items: T[]; page: number; pageSize: number; total: number }

export type PlayerStatus = 'PendingRegistration' | 'Active' | 'OnLoan' | 'Archived' | 'Anonymized';
export type MatchStatus = 'Scheduled' | 'Suspended' | 'Postponed' | 'Played' | 'Cancelled';
export type MatchVenue = 'Home' | 'Away' | 'Neutral';

/** Команда клубу. */
export interface Team { id: string; name: string; category: string; ageGroup: string | null; version: number }

/** Гравець; чутливі поля заповнені лише для Admin/Legal/HR. */
export interface Player {
  id: string; firstName: string; lastName: string; firstNameEn: string; lastNameEn: string; birthDate: string; isMinor: boolean;
  nationalities: string[]; positions: string[]; preferredFoot: string | null; heightCm: number | null; weightKg: number | null;
  shirtNumber: number | null; teamId: string; status: PlayerStatus; photoObjectKey: string | null;
  passportNo: string | null; guardianContact: string | null; version: number;
}

/** Матч. */
export interface Match {
  id: string; competition: string; opponent: string; kickoffAt: string; venue: MatchVenue; status: MatchStatus;
  postponedTo: string | null; result: string | null; version: number;
}

/** Запис журналу змін (`audit.change_log`). */
export interface ChangeLogItem {
  id: string; entityType: string; entityId: string; action: string; changedBy: string | null; changedAt: string;
  changes: { field: string; old: unknown; new: unknown }[]; reason: string | null; correlationId: string | null;
}

/** Запис журналу доступу (`audit.access_log`). */
export interface AccessLogItem { id: string; userId: string | null; resourceType: string; resourceId: string; action: string; at: string; ip: string | null }

/** Користувач у адміністративному API. */
export interface AdminUser {
  id: string; email: string; locale: string; isActive: boolean; lockedUntil: string | null; twoFactorEnabled: boolean;
  roles: string[]; teamIds: string[];
}

/** Запис журналу входів. */
export interface LoginAuditItem { id: number; userId: string | null; loginName: string; success: boolean; ip: string | null; userAgent: string | null; at: string; reason: string | null }

/** Запис журналу змін облікових записів. */
export interface IdentityChange {
  id: string; entityType: string; entityId: string; action: string; changedBy: string | null; changedAt: string; reason: string | null;
  changes: { field: string; old: string | null; new: string | null }[];
}

export type ClearanceState = 'Cleared' | 'LimitedClearance' | 'IndividualTraining' | 'NotCleared';
export type Severity = 'Mild' | 'Moderate' | 'Severe';
export type CaseType = 'Injury' | 'Illness' | 'Other';
export type RecordType = 'Examination' | 'Imaging' | 'Treatment' | 'Rehab' | 'Note';

/** Статус допуску гравця (без діагнозу). */
export interface Clearance {
  playerId: string; playerName: string | null; teamId: string; status: ClearanceState; reasonPublic: string | null;
  restrictions: string | null; expectedReturnDate: string | null; changedAt: string | null; version: number;
}

/** Медичний випадок (містить діагноз: лише для ролі Medical). */
export interface MedicalCase {
  id: string; playerId: string; playerName: string | null; openedAt: string; closedAt: string | null; caseType: CaseType; bodyArea: string | null;
  severity: Severity; diagnosis: string; mechanism: string | null; expectedReturnDate: string | null; status: 'Open' | 'Closed'; version: number;
}

/** Медичний запис (append-only). */
export interface MedicalRecord {
  id: string; playerId: string; caseId: string | null; recordType: RecordType; recordedAt: string; authorId: string; clinicalNotes: string;
  attachmentKeys: string[]; voidedAt: string | null; voidedBy: string | null; voidReason: string | null;
}

/** Запланований огляд. */
export interface Checkup { id: string; playerId: string; playerName: string | null; caseId: string | null; dueAt: string; kind: string; doneAt: string | null }

/** Медична картка гравця. */
export interface MedicalCard { playerId: string; bloodType: string | null; allergies: string | null; chronicConditions: string | null; version: number }

/** Тренер, що може погодити перехід у LimitedClearance. */
export interface Approver { userId: string; fullName: string; position: string }

export type SquadStatus = 'Draft' | 'Submitted' | 'NeedsReview';
export type SquadRole = 'Starter' | 'Substitute';

/** Гравець заявки. */
export interface SquadPlayer { playerId: string; fullName: string; teamId: string; role: SquadRole; clearance: ClearanceState }

/** Заявка на матч. */
export interface Squad { matchId: string; status: SquadStatus; needsReview: boolean; submittedAt: string | null; players: SquadPlayer[]; version: number }

export type SessionStatus = 'Planned' | 'Done' | 'Cancelled';
export type Participation = 'Full' | 'Modified' | 'Individual' | 'Absent';
export type LoadFlagKind = 'Low' | 'Normal' | 'High';

/** Вправа тренування. */
export interface Exercise { id: string; order: number; name: string; durationMin: number; intensity: number; plannedLoad: number }

/** Попередження про допуск учасника (без діагнозу). */
export interface ClearanceWarning { playerId: string; playerName: string | null; status: ClearanceState; restrictions: string | null; expectedReturnDate: string | null }

/** Тренування (у списку — без вправ, учасників і попереджень). */
export interface TrainingSession {
  id: string; teamId: string; microcycleId: string | null; startsAt: string; durationMin: number; type: string; plannedLoad: number;
  status: SessionStatus; cancelReason: string | null; version: number;
  exercises: Exercise[] | null; participants: { playerId: string; playerName: string | null; participation: Participation }[] | null;
  warnings: ClearanceWarning[] | null;
}

/** Мікроцикл. */
export interface Microcycle { id: string; teamId: string; startDate: string; endDate: string; goal: string | null; templateOf: string | null; version: number }

/** Помилка рядка імпорту. */
export interface ImportRowError { row: number; code: string; message: string }

/** Звіт про імпорт навантаження. */
export interface ImportReport { id: string; source: 'Api' | 'Csv' | 'Manual'; importedAt: string; rowsTotal: number; rowsOk: number; rowsFailed: number; errors: ImportRowError[] }

/** Рядок таблиці навантаження й готовності команди. */
export interface LoadFlagRow { playerId: string; playerName: string; clearance: ClearanceState; acuteLoad: number; chronicLoad: number; acwr: number | null; flag: LoadFlagKind; minutes7d: number }

/** Прапорці навантаження команди на дату. */
export interface TeamLoadFlags { teamId: string; date: string | null; highThreshold: number; lowThreshold: number; items: LoadFlagRow[] }

/** Навантаження за день. */
export interface DailyLoad { date: string; sessionLoad: number; minutes: number; players?: number }

/** Навантаження команди за період. */
export interface TeamLoad { teamId: string; from: string; to: string; daily: DailyLoad[] }

/** Навантаження гравця за період. */
export interface PlayerLoad { playerId: string; from: string; to: string; daily: DailyLoad[] }

export type Recommendation = 'Sign' | 'Monitor' | 'Reject';

/** Кандидат. */
export interface Candidate {
  id: string; firstName: string; lastName: string; birthDate: string; nationalities: string[]; currentClub: string | null; positions: string[];
  agentContact: string | null; marketValueEstimate: number | null; convertedPlayerId: string | null; createdBy: string; reportCount: number; avgOverall: number | null; version: number;
}

/** Критерій оцінювання. */
export interface Criterion { key: string; nameUk: string; nameEn: string; positionGroup: string | null }

/** Скаутський звіт. */
export interface ScoutReport {
  id: string; candidateId: string; scoutId: string; matchObserved: string; observedAt: string; ratings: Record<string, number>; overallRating: number; potentialRating: number;
  recommendation: Recommendation; comment: string | null; videoLinks: string[]; clientGeneratedId: string; createdOffline: boolean; createdAt: string; version: number;
}

/** Тіло створення звіту (ідемпотентне за `clientGeneratedId`). */
export interface ReportInput {
  clientGeneratedId: string; candidateId: string; matchObserved: string; observedAt: string; ratings: Record<string, number>; overallRating: number; potentialRating: number;
  recommendation: Recommendation; comment: string | null; videoLinks: string[]; createdOffline: boolean;
}

/** Шорт-лист. */
export interface Shortlist { id: string; title: string; position: string; season: string; ownerId: string; version: number; items: { candidateId: string; rank: number; note: string | null; name: string | null }[] | null }

/** Порівняння кандидатів. */
export interface Comparison {
  criteria: Criterion[];
  candidates: { candidateId: string; name: string; reports: number; avgOverall: number | null; avgPotential: number | null; ratings: Record<string, number> }[];
}

export type ContractStatus = 'Draft' | 'Active' | 'Expired' | 'Terminated';
export type TransferStatus = 'Negotiation' | 'TermsAgreed' | 'Signed' | 'SubmittedForRegistration' | 'Registered' | 'Cancelled';

/** Контракт (для Executive суми приховані: `null`). */
export interface Contract {
  id: string; partyType: 'Player' | 'Staff'; partyId: string; partyName: string | null; contractType: string; startDate: string; endDate: string;
  salary: number | null; currency: string; bonusTerms: string | null; extensionOptionUntil: string | null; releaseClause: number | null; status: ContractStatus; daysLeft: number; version: number;
}

/** Агрегати контрактів. */
export interface ContractsSummary { active: number; draft: number; expiringIn180Days: number; payrollByCurrency: Record<string, number> }

/** Версія документа контракту. */
export interface ContractDocument { version: number; fileName: string; contentType: string; sizeBytes: number; sha256: string; uploadedBy: string; uploadedAt: string; note: string | null }

/** Посилання на завантаження. */
export interface Download { version: number; fileName: string; url: string; expiresAt: string }

/** Порівняння версій документа. */
export interface DocumentCompare { from: ContractDocument; to: ContractDocument; identical: boolean; sizeDelta: number; fromDownload: Download; toDownload: Download; textDiff: string[] | null }

/** Трансферне вікно. */
export interface TransferWindow { id: string; name: string; opensAt: string; closesAt: string; registrationDeadline: string }

/** Трансфер. */
export interface Transfer {
  id: string; direction: 'In' | 'Out'; kind: string; playerId: string | null; candidateId: string | null; subjectName: string | null; counterpartyClub: string; fee: number | null;
  status: TransferStatus; windowId: string; responsibleId: string | null; cancelReason: string | null; nextStage: TransferStatus | null; missingForNext: string[]; version: number;
}

/** Документ трансферу. */
export interface TransferDocument { id: string; docType: string; fileName: string; sizeBytes: number; uploadedAt: string; uploadedBy: string }

/** Картка трансферу. */
export interface TransferDetail { transfer: Transfer; documents: TransferDocument[]; requirements: { stage: TransferStatus; docType: string; mandatory: boolean }[] }

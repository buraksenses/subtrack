export interface ActiveSession {
  id: string;
  createdAt: string;
  expiresAt: string;
  isCurrent: boolean;
  clientLabel?: string | null;
  lastRenewedAt?: string;
}

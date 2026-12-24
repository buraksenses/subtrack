export class ApiError extends Error {
  constructor(public readonly status: number, message: string) {
    super(message);
    this.name = "ApiError";
  }
}

export class SessionEndedError extends Error {
  constructor(message = "Oturumunuz sona erdi. Lütfen yeniden giriş yapın.") {
    super(message);
    this.name = "SessionEndedError";
  }
}

export class OfflineError extends Error {
  constructor() {
    super("İnternet bağlantınızı kontrol edip tekrar deneyin.");
    this.name = "OfflineError";
  }
}

export class SessionStorageError extends Error {
  constructor() {
    super("Güvenli oturum deposuna erişilemiyor. Tekrar deneyin.");
    this.name = "SessionStorageError";
  }
}

export type Tokens = { accessToken: string; refreshToken: string; expiresIn: number };
export interface RefreshStore {
  read(): Promise<string | null>;
  write(token: string): Promise<void>;
  remove(): Promise<void>;
}

export function createMemoryStore(): RefreshStore {
  let value: string | null = null;
  return {
    read: async () => value,
    write: async token => { value = token; },
    remove: async () => { value = null; },
  };
}

type Transport = <T>(path: string, method?: string, body?: unknown, token?: string) => Promise<T>;
type Session = {
  tokens: Tokens;
  expires: number;
  refreshing?: Promise<string>;
  closing: boolean;
};

function validTokens(tokens: Tokens): boolean {
  return !!tokens && typeof tokens.accessToken === "string" && !!tokens.accessToken
    && typeof tokens.refreshToken === "string" && !!tokens.refreshToken
    && Number.isFinite(tokens.expiresIn) && tokens.expiresIn > 0;
}

export class SessionClient {
  private current: Session | null = null;
  private storageTail: Promise<void> = Promise.resolve();
  private storageDirty = false;
  private restoring?: Promise<boolean>;

  constructor(
    private readonly transport: Transport,
    private readonly onEnded: (notice?: string, storageFailed?: boolean) => void,
    private readonly now = Date.now,
    private readonly store: RefreshStore = createMemoryStore(),
    private readonly isOffline: () => Promise<boolean> = async () => false,
  ) {}

  // A FIFO mutex for native storage I/O. A rejected operation cannot poison the queue.
  private serial<T>(action: () => Promise<T>): Promise<T> {
    const result = this.storageTail.then(action);
    this.storageTail = result.then(() => undefined, () => undefined);
    return result;
  }

  private async erase(): Promise<void> {
    try {
      await this.store.remove();
      this.storageDirty = false;
    } catch {
      this.storageDirty = true;
      throw new SessionStorageError();
    }
  }

  private save(session: Session, token: string): Promise<void> {
    return this.serial(async () => {
      this.check(session, true);
      // Logout owns cleanup once closing begins. It can still use rotated AT in memory.
      if (session.closing) return;
      try {
        await this.store.write(token);
        this.storageDirty = false;
      } catch {
        this.storageDirty = true;
        throw new SessionStorageError();
      }
    });
  }

  async start(tokens: Tokens): Promise<void> {
    if (!validTokens(tokens)) throw new Error("Geçersiz oturum yanıtı.");
    const session: Session = { tokens, expires: this.now() + tokens.expiresIn * 1000, closing: false };
    this.current = session;
    try {
      await this.save(session, tokens.refreshToken);
      this.check(session);
    } catch (error) {
      if (this.current === session && !session.closing) {
        await this.clear("Oturum güvenli biçimde kaydedilemedi. Lütfen yeniden giriş yapın.");
      }
      throw error;
    }
  }

  // Stable across token rotation but never shared across different logins.
  capture(): object | null { return this.current; }
  isCurrent(scope: object | null): boolean {
    return scope !== null && this.current === scope && !this.current.closing;
  }

  async clear(notice?: string): Promise<void> {
    this.current = null;
    try {
      await this.serial(() => this.erase());
    } catch (error) {
      if (!this.current) this.onEnded(notice, true);
      throw error;
    }
    if (!this.current) this.onEnded(notice);
  }

  // Startup and manual retry share one restore attempt, including a pending rotation.
  restore(): Promise<boolean> {
    if (this.restoring) return this.restoring;
    const flight = this.restoreCore();
    this.restoring = flight;
    void flight.then(
      () => { if (this.restoring === flight) this.restoring = undefined; },
      () => { if (this.restoring === flight) this.restoring = undefined; },
    );
    return flight;
  }

  private async restoreCore(): Promise<boolean> {
    if (this.current) return !this.current.closing;
    const token = await this.serial(async () => {
      // A previous failed erase must never lead to restoring that same credential.
      if (this.storageDirty) await this.erase();
      try { return await this.store.read(); }
      catch { throw new SessionStorageError(); }
    });
    if (!token) return false;
    const session: Session = {
      tokens: { accessToken: "", refreshToken: token, expiresIn: 0 },
      expires: 0,
      closing: false,
    };
    this.current = session;
    try {
      await this.refresh(session);
      this.check(session);
      return true;
    } catch (error) {
      // Known pre-dispatch offline / pre-rotation 429 can be retried explicitly.
      if (this.current === session && !session.closing) this.current = null;
      throw error;
    }
  }

  private check(session: Session, allowClosing = false): void {
    if (this.current !== session || (session.closing && !allowClosing))
      throw new SessionEndedError("Oturum değişti.");
  }

  private refresh(session: Session, rejectedAccess?: string, allowClosing = false): Promise<string> {
    this.check(session, allowClosing);
    if (session.refreshing) return session.refreshing;
    if (rejectedAccess && rejectedAccess !== session.tokens.accessToken)
      return Promise.resolve(session.tokens.accessToken);

    const flight = this.rotate(session).catch(async error => {
      this.check(session, true);
      // No request was dispatched when offline; explicit 429 is before rotation.
      if (error instanceof OfflineError || (error instanceof ApiError && error.status === 429))
        throw error;
      const ended = error instanceof ApiError && error.status === 401
        ? new SessionEndedError()
        : new SessionEndedError("Oturum yenilenemedi. Lütfen yeniden giriş yapın.");
      await this.clear(ended.message);
      throw ended;
    });
    session.refreshing = flight;
    void flight.then(
      () => { if (session.refreshing === flight) session.refreshing = undefined; },
      () => { if (session.refreshing === flight) session.refreshing = undefined; },
    );
    return flight;
  }

  private async rotate(session: Session): Promise<string> {
    if (await this.isOffline()) throw new OfflineError();
    this.check(session, true);
    const old = session.tokens.refreshToken;

    // Remove BEFORE dispatch. Process death after server commit must not replay RT1.
    // If remove fails, no refresh is sent.
    await this.serial(async () => {
      this.check(session, true);
      await this.erase();
    });
    this.check(session, true);

    let tokens: Tokens;
    try {
      tokens = await this.transport<Tokens>("/auth/refresh", "POST", { refreshToken: old });
    } catch (error) {
      if (error instanceof ApiError && error.status === 429) await this.save(session, old);
      throw error;
    }
    this.check(session, true);
    if (!validTokens(tokens)) throw new Error("Geçersiz oturum yanıtı.");
    session.tokens = tokens;
    session.expires = this.now() + tokens.expiresIn * 1000;
    // Publish new AT to callers only after RT is durably saved (unless logging out).
    await this.save(session, tokens.refreshToken);
    this.check(session, true);
    return tokens.accessToken;
  }

  private async access(session: Session, allowClosing: boolean): Promise<string> {
    this.check(session, allowClosing);
    if (session.refreshing) return session.refreshing;
    if (session.tokens.accessToken && this.now() < session.expires - 30000) return session.tokens.accessToken;
    return this.refresh(session, undefined, allowClosing);
  }

  private async send<T>(session: Session, path: string, method: string, body: unknown, allowClosing: boolean): Promise<T> {
    const access = await this.access(session, allowClosing);
    this.check(session, allowClosing);
    try {
      const result = await this.transport<T>(path, method, body, access);
      this.check(session, allowClosing);
      return result;
    } catch (error) {
      this.check(session, allowClosing);
      if (!(error instanceof ApiError) || error.status !== 401) throw error;
      const fresh = await this.refresh(session, access, allowClosing);
      this.check(session, allowClosing);
      try {
        const result = await this.transport<T>(path, method, body, fresh);
        this.check(session, allowClosing);
        return result;
      } catch (retryError) {
        this.check(session, allowClosing);
        if (retryError instanceof ApiError && retryError.status === 401) {
          const ended = new SessionEndedError();
          await this.clear(ended.message);
          throw ended;
        }
        throw retryError;
      }
    }
  }

  async request<T>(path: string, method = "GET", body?: unknown): Promise<T> {
    const session = this.current;
    if (!session) throw new SessionEndedError("Lütfen giriş yap.");
    return this.send<T>(session, path, method, body, false);
  }

  async logout(all = false): Promise<void> {
    const session = this.current;
    if (!session || session.closing) return;
    session.closing = true;
    // Queue deletion behind any write already in progress, before remote logout.
    // Even if native storage fails, attempt server revocation and retry local deletion.
    try {
      await this.serial(async () => {
        this.check(session, true);
        await this.erase();
      });
    } catch { /* Retried by clear in finally. */ }
    try {
      await this.send<void>(session, all ? "/auth/logout-all" : "/auth/logout", "POST", undefined, true);
    } finally {
      if (this.current === session) await this.clear();
    }
  }
}

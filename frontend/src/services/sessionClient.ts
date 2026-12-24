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

export type Tokens = { accessToken: string; refreshToken: string; expiresIn: number };
type Transport = <T>(path: string, method?: string, body?: unknown, token?: string) => Promise<T>;
type Session = {
  tokens: Tokens;
  expires: number;
  refreshing?: Promise<string>;
  closing: boolean;
};

export class SessionClient {
  private current: Session | null = null;

  constructor(
    private readonly transport: Transport,
    private readonly onEnded: (notice?: string) => void,
    private readonly now = Date.now,
  ) {}

  start(tokens: Tokens): void {
    this.current = { tokens, expires: this.now() + tokens.expiresIn * 1000, closing: false };
  }

  // Stable across token rotation but never shared across different logins.
  capture(): object | null { return this.current; }
  isCurrent(scope: object | null): boolean { return scope !== null && this.current === scope; }

  clear(notice?: string): void {
    if (!this.current) return;
    this.current = null;
    this.onEnded(notice);
  }

  private check(session: Session, allowClosing = false): void {
    if (this.current !== session || (session.closing && !allowClosing))
      throw new SessionEndedError("Oturum değişti.");
  }

  private refresh(session: Session, rejectedAccess?: string, allowClosing = false): Promise<string> {
    this.check(session, allowClosing);
    if (session.refreshing) return session.refreshing;
    // A late 401 may belong to a token already replaced by another request.
    if (rejectedAccess && rejectedAccess !== session.tokens.accessToken)
      return Promise.resolve(session.tokens.accessToken);

    const flight = this.transport<Tokens>("/auth/refresh", "POST", {
      refreshToken: session.tokens.refreshToken,
    }).then(tokens => {
      this.check(session, true);
      session.tokens = tokens;
      session.expires = this.now() + tokens.expiresIn * 1000;
      return tokens.accessToken;
    }).catch(error => {
      // An explicit 429 is issued before refresh processing. Other failures may
      // conceal a committed rotation; never automatically replay the old secret.
      if (this.current === session && !(error instanceof ApiError && error.status === 429)) {
        const ended = error instanceof ApiError && error.status === 401
          ? new SessionEndedError()
          : new SessionEndedError("Oturum yenilenemedi. Lütfen yeniden giriş yapın.");
        this.clear(ended.message);
        throw ended;
      }
      this.check(session, true);
      throw error;
    });
    session.refreshing = flight;
    void flight.then(
      () => { if (session.refreshing === flight) session.refreshing = undefined; },
      () => { if (session.refreshing === flight) session.refreshing = undefined; },
    );
    return flight;
  }

  private async access(session: Session, allowClosing: boolean): Promise<string> {
    this.check(session, allowClosing);
    if (session.refreshing) return session.refreshing;
    if (this.now() < session.expires - 30000) return session.tokens.accessToken;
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
      // Only retry a 401, and at most once. Never retry mutations on network/5xx errors.
      try {
        const result = await this.transport<T>(path, method, body, fresh);
        this.check(session, allowClosing);
        return result;
      } catch (retryError) {
        this.check(session, allowClosing);
        if (retryError instanceof ApiError && retryError.status === 401) {
          const ended = new SessionEndedError();
          this.clear(ended.message);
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
    try {
      await this.send<void>(session, all ? "/auth/logout-all" : "/auth/logout", "POST", undefined, true);
    } finally {
      // Local logout is unconditional, even when remote revocation cannot be confirmed.
      // Never clear a different session created while an old request was running.
      if (this.current === session) this.clear();
    }
  }
}

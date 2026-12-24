import { createContext, useCallback, useContext, useEffect, useState, useRef, type ReactNode } from "react";
import { Alert } from "react-native";
import { api } from "../services/api";
import { getClientLabel } from "../services/clientLabel";
import type { ActiveSession } from "../models/ActiveSession";
import { isDefinitelyOffline } from "../services/network";
import { createRefreshStore } from "../services/refreshStore";
import { ApiError, SessionClient, SessionEndedError, SessionStorageError, type Tokens } from "../services/sessionClient";
import type { CreateSubscription, Subscription } from "../models/Subscription";

type AuthStatus = "initializing" | "authenticated" | "unauthenticated" | "unavailable";

interface State {
  status: AuthStatus;
  signedIn: boolean;
  sessionNotice: string | null;
  subscriptions: Subscription[];
  restoreSession: () => Promise<void>;
  forgetSession: () => Promise<void>;
  login: (email: string, password: string, register: boolean) => Promise<"signed-in" | "confirmation-required">;
  listSessions: () => Promise<ActiveSession[]>;
  revokeSession: (id: string) => Promise<void>;
  logout: () => Promise<void>;
  logoutAll: () => Promise<void>;
  deleteAccount: () => Promise<void>;
  reload: () => Promise<void>;
  addSubscription: (data: CreateSubscription) => Promise<void>;
  removeSubscription: (id: string) => Promise<void>;
}

const Context = createContext<State | undefined>(undefined);

function unavailableMessage(error: unknown): string {
  if (error instanceof ApiError && error.status === 429)
    return "Çok fazla istek gönderildi. Biraz bekleyip tekrar deneyin.";
  if (error instanceof SessionStorageError) return error.message;
  return "Oturum doğrulanamadı. Bağlantınızı kontrol edip tekrar deneyin.";
}

export function SubscriptionProvider({ children }: { children: ReactNode }) {
  const [status, setStatus] = useState<AuthStatus>("initializing");
  const [subscriptions, setSubscriptions] = useState<Subscription[]>([]);
  const [sessionNotice, setSessionNotice] = useState<string | null>(null);
  const [client] = useState(() => new SessionClient(api, (notice, storageFailed) => {
    setSubscriptions([]);
    setSessionNotice(storageFailed ? "Güvenli oturum deposu temizlenemedi. Tekrar deneyin." : notice ?? null);
    setStatus(storageFailed ? "unavailable" : "unauthenticated");
  }, Date.now, createRefreshStore(), isDefinitelyOffline));
  const loginPending = useRef(false);
  const restorePending = useRef(false);

  const reload = useCallback(async () => {
    const scope = client.capture();
    const rows = await client.request<Subscription[]>("/subscriptions");
    if (client.isCurrent(scope)) setSubscriptions(rows);
  }, [client]);

  const restoreSession = useCallback(async () => {
    if (restorePending.current || loginPending.current) return;
    restorePending.current = true;
    setStatus("initializing");
    setSessionNotice(null);
    try {
      if (!await client.restore()) {
        setStatus("unauthenticated");
        return;
      }
      const scope = client.capture();
      await reload();
      if (client.isCurrent(scope)) setStatus("authenticated");
    } catch (error) {
      if (!(error instanceof SessionEndedError)) {
        setSessionNotice(unavailableMessage(error));
        setStatus("unavailable");
      }
    } finally {
      restorePending.current = false;
    }
  }, [client, reload]);

  useEffect(() => {
    void Promise.resolve().then(restoreSession);
  }, [restoreSession]);

  const forgetSession = async () => {
    if (restorePending.current || loginPending.current) return;
    restorePending.current = true;
    setStatus("initializing");
    try {
      if (client.capture()) await client.logout();
      else await client.clear();
    } catch (error) {
      if (error instanceof SessionStorageError) {
        setSessionNotice(unavailableMessage(error));
        setStatus("unavailable");
      } else {
        Alert.alert("Çıkış doğrulanamadı", "Sunucudaki oturumun kapatıldığı doğrulanamadı.");
      }
    } finally {
      restorePending.current = false;
    }
  };

  const login = async (email: string, password: string, register: boolean) => {
    if (status !== "unauthenticated" || restorePending.current || loginPending.current || client.capture())
      throw new Error("Oturum işlemi zaten devam ediyor.");
    loginPending.current = true;
    try {
      if (register) {
        const result = await api<{ requiresEmailConfirmation?: boolean } | undefined>("/auth/register", "POST", { email, password });
        if (result?.requiresEmailConfirmation) return "confirmation-required" as const;
      }
      const tokens = await api<Tokens>("/auth/login", "POST", { email, password }, undefined,
        { "X-Subviora-Device": getClientLabel() });
      setSessionNotice(null);
      await client.start(tokens);
      const scope = client.capture();
      try {
        await reload();
        if (client.isCurrent(scope)) setStatus("authenticated");
      } catch (error) {
        // A valid session can survive a failed initial GET; retry from the status screen.
        if (!(error instanceof SessionEndedError)) {
          setSessionNotice(unavailableMessage(error));
          setStatus("unavailable");
        }
      }
      return "signed-in" as const;
    } finally {
      loginPending.current = false;
    }
  };

  const listSessions = useCallback(async () => {
    const scope = client.capture();
    const rows = await client.request<ActiveSession[]>("/auth/sessions");
    if (!client.isCurrent(scope)) throw new SessionEndedError("Oturum değişti.");
    return rows;
  }, [client]);

  const revokeSession = useCallback(async (id: string) => {
    const scope = client.capture();
    await client.request("/auth/sessions/" + encodeURIComponent(id), "DELETE");
    if (!client.isCurrent(scope)) throw new SessionEndedError("Oturum değişti.");
  }, [client]);

  const addSubscription = async (data: CreateSubscription) => {
    const scope = client.capture();
    await client.request("/subscriptions", "POST", data);
    if (client.isCurrent(scope)) await reload();
    if (!client.isCurrent(scope)) throw new SessionEndedError("Oturum değişti.");
  };

  const removeSubscription = async (id: string) => {
    const scope = client.capture();
    try {
      await client.request("/subscriptions/" + id, "DELETE");
      if (client.isCurrent(scope)) await reload();
    } catch (error) {
      if (!(error instanceof SessionEndedError)) Alert.alert("Hata", String(error));
    }
  };

  const deleteAccount = async () => {
    const scope = client.capture();
    await client.request("/account", "DELETE");
    if (client.isCurrent(scope)) await client.clear();
  };

  return (
    <Context.Provider value={{
      status, signedIn: status === "authenticated", sessionNotice, subscriptions,
      restoreSession, forgetSession, login, listSessions, revokeSession,
      logout: () => client.logout(), logoutAll: () => client.logout(true),
      deleteAccount, reload, addSubscription, removeSubscription,
    }}>
      {children}
    </Context.Provider>
  );
}

export function useSubscriptions() {
  const state = useContext(Context);
  if (!state) throw new Error("Missing provider");
  return state;
}

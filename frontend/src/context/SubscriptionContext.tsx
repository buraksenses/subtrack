import { createContext, useContext, useState, useRef, type ReactNode } from "react";
import { Alert } from "react-native";
import { api } from "../services/api";
import { SessionClient, SessionEndedError, type Tokens } from "../services/sessionClient";
import type { CreateSubscription, Subscription } from "../models/Subscription";

interface State {
  signedIn: boolean;
  sessionNotice: string | null;
  subscriptions: Subscription[];
  login: (email: string, password: string, register: boolean) => Promise<void>;
  logout: () => Promise<void>;
  logoutAll: () => Promise<void>;
  deleteAccount: () => Promise<void>;
  reload: () => Promise<void>;
  addSubscription: (data: CreateSubscription) => Promise<void>;
  removeSubscription: (id: string) => Promise<void>;
}

const Context = createContext<State | undefined>(undefined);

export function SubscriptionProvider({ children }: { children: ReactNode }) {
  const [signedIn, setSignedIn] = useState(false);
  const [subscriptions, setSubscriptions] = useState<Subscription[]>([]);
  const [sessionNotice, setSessionNotice] = useState<string | null>(null);
  const [client] = useState(() => new SessionClient(api, (notice) => {
    setSessionNotice(notice ?? null);
    setSignedIn(false);
    setSubscriptions([]);
  }));
  const loginPending = useRef(false);

  const reload = async () => {
    const scope = client.capture();
    const rows = await client.request<Subscription[]>("/subscriptions");
    if (client.isCurrent(scope)) setSubscriptions(rows);
  };

  const login = async (email: string, password: string, register: boolean) => {
    if (loginPending.current || client.capture()) throw new Error("Oturum işlemi zaten devam ediyor.");
    loginPending.current = true;
    try {
      if (register) await api("/auth/register", "POST", { email, password });
      const tokens = await api<Tokens>("/auth/login", "POST", { email, password });
      setSessionNotice(null);
      client.start(tokens);
      try {
        await reload();
        if (!client.capture()) throw new Error("Oturum değişti.");
        setSignedIn(true);
      } catch (error) {
        // If initial data loading fails, do not leave a hidden local session.
        try { await client.logout(); } catch { /* Local session is already cleared. */ }
        throw error;
      }
    } finally {
      loginPending.current = false;
    }
  };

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
    if (client.isCurrent(scope)) client.clear();
  };

  return (
    <Context.Provider value={{
      signedIn, sessionNotice, subscriptions, login,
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

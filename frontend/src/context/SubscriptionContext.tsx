import { createContext, ReactNode, useContext, useState } from "react";

import * as Crypto from "expo-crypto";

import { CreateSubscription, Subscription } from "../models/Subscription";

interface SubscriptionContextType {
  subscriptions: Subscription[];
  addSubscription: (data: CreateSubscription) => void;
  removeSubscription: (id: string) => void;
}

const SubscriptionContext = createContext<SubscriptionContextType | undefined>(
  undefined,
);

export function SubscriptionProvider({ children }: { children: ReactNode }) {
  const [subscriptions, setSubscriptions] = useState<Subscription[]>([]);

  const addSubscription = (data: CreateSubscription) => {
    const newSubscription: Subscription = {
      ...data,
      id: Crypto.randomUUID(),
    };

    setSubscriptions((prev) => [...prev, newSubscription]);
  };

  const removeSubscription = (id: string) => {
    setSubscriptions((prev) => prev.filter((item) => item.id !== id));
  };

  return (
    <SubscriptionContext.Provider
      value={{
        subscriptions,
        addSubscription,
        removeSubscription,
      }}
    >
      {children}
    </SubscriptionContext.Provider>
  );
}

export function useSubscriptions() {
  const context = useContext(SubscriptionContext);

  if (!context) {
    throw new Error("SubscriptionProvider bulunamadı.");
  }

  return context;
}

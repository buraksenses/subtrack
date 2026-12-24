// Web has no native Keychain/Keystore. Never fall back to browser localStorage.
import { createMemoryStore } from "./sessionClient";

export const createRefreshStore = createMemoryStore;

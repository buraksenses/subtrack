import * as SecureStore from "expo-secure-store";
import type { RefreshStore } from "./sessionClient";

const key = "subtrack.refresh-token.v1";
const options: SecureStore.SecureStoreOptions = {
  keychainAccessible: SecureStore.WHEN_UNLOCKED_THIS_DEVICE_ONLY,
};

export function createRefreshStore(): RefreshStore {
  return {
    read: () => SecureStore.getItemAsync(key, options),
    write: token => SecureStore.setItemAsync(key, token, options),
    remove: () => SecureStore.deleteItemAsync(key, options),
  };
}

import * as Network from "expo-network";

export async function isDefinitelyOffline(): Promise<boolean> {
  try {
    const state = await Network.getNetworkStateAsync();
    return state.type === Network.NetworkStateType.NONE
      || (state.type !== Network.NetworkStateType.UNKNOWN && state.isInternetReachable === false);
  } catch {
    // Unknown state is not proof that a request cannot be sent.
    return false;
  }
}

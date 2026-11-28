const base = process.env.EXPO_PUBLIC_API_URL;
export async function api<T>(path: string, method = "GET", body?: unknown, token?: string): Promise<T> {
  if (!base) throw new Error("EXPO_PUBLIC_API_URL is missing");
  const response = await fetch(base.replace(/\/$/, "") + path, {
    method, headers: { "Content-Type": "application/json", ...(token ? { Authorization: "Bearer " + token } : {}) },
    ...(body === undefined ? {} : { body: JSON.stringify(body) })
  });
  if (!response.ok) throw new Error("API error: " + response.status);
  return response.status === 204 || response.headers.get("content-length") === "0" ? undefined as T : await response.text().then(t => t ? JSON.parse(t) : undefined);
}

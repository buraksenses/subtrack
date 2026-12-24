import { ApiError } from "./sessionClient";
const base = process.env.EXPO_PUBLIC_API_URL;
export async function api<T>(path: string, method = "GET", body?: unknown, token?: string): Promise<T> {
  if (!base) throw new Error("EXPO_PUBLIC_API_URL is missing");
  const response = await fetch(base.replace(/\/$/, "") + path, {
    method, headers: { "Content-Type": "application/json", ...(token ? { Authorization: "Bearer " + token } : {}) },
    ...(body === undefined ? {} : { body: JSON.stringify(body) })
  });
  if (!response.ok) {
    const raw = await response.text();
    let message = raw;
    try {
      const problem = JSON.parse(raw);
      message = problem.errors
        ? Object.values(problem.errors).flat().join("\n")
        : problem.detail || problem.title || raw;
    } catch { /* Plain text response */ }
    throw new ApiError(response.status, message || "API error: " + response.status);
  }
  return response.status === 204 || response.headers.get("content-length") === "0" ? undefined as T : await response.text().then(t => t ? JSON.parse(t) : undefined);
}

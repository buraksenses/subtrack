import { ApiError } from "./sessionClient";

const base = process.env.EXPO_PUBLIC_API_URL;
const timeoutMs = 15000;

export async function api<T>(path: string, method = "GET", body?: unknown, token?: string, extraHeaders?: Record<string, string>): Promise<T> {
  if (!base) throw new Error("EXPO_PUBLIC_API_URL is missing");
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), timeoutMs);
  try {
    const response = await fetch(base.replace(/\/$/, "") + path, {
      method, signal: controller.signal,
      headers: { ...extraHeaders, "Content-Type": "application/json", ...(token ? { Authorization: "Bearer " + token } : {}) },
      ...(body === undefined ? {} : { body: JSON.stringify(body) }),
    });
    const raw = await response.text();
    if (!response.ok) {
      let message = raw;
      try {
        const problem = JSON.parse(raw);
        message = problem.errors
          ? Object.values(problem.errors).flat().join("\n")
          : problem.detail || problem.title || raw;
      } catch { /* Plain text response */ }
      throw new ApiError(response.status, message || "API error: " + response.status);
    }
    return (raw ? JSON.parse(raw) : undefined) as T;
  } catch (error) {
    if (controller.signal.aborted) throw new Error("Sunucu yanıtı zaman aşımına uğradı.");
    throw error;
  } finally {
    clearTimeout(timer);
  }
}

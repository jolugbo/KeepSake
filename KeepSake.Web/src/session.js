export const API_BASE = (import.meta.env.VITE_API_BASE_URL || "https://localhost:7034").replace(/\/$/, "");
const SESSION_KEY = "keepsake-session";

export function getSession() {
  try {
    const session = JSON.parse(localStorage.getItem(SESSION_KEY) || "null");
    if (!session?.token || new Date(session.expiresAt) <= new Date()) return null;
    return session;
  } catch {
    return null;
  }
}

export function saveSession(result) {
  const session = {
    token: result.token,
    expiresAt: result.expiresAt,
    roles: result.roles || [],
    email: result.email,
    fullName: result.fullName,
    emailConfirmed: result.emailConfirmed,
  };
  localStorage.setItem(SESSION_KEY, JSON.stringify(session));
  return session;
}

let orderToken = "";
/** Lets this page act for one order through its private link, without a sign-in. */
export const openOrderLink = (token) => { orderToken = token || ""; };
export const orderLink = () => orderToken;

export function clearSession() {
  localStorage.removeItem(SESSION_KEY);
}

export const isAdmin = (session) => Boolean(session?.roles?.some((role) => role === "Admin" || role === "SuperAdmin"));
export const isDesigner = (session) => Boolean(session?.roles?.includes("Designer"));

/** Each kind of user lands in their own workspace after signing in. */
export function homeFor(session) {
  if (isAdmin(session)) return "/admin";
  if (isDesigner(session)) return "/designer";
  return "/account";
}

/** Follows the page a link asked for, but only on this site and only where this user has access. */
export function destinationFor(session, next) {
  if (!next || !/^\/(?![/\\])/.test(next)) return homeFor(session);
  if (next.startsWith("/admin") && !isAdmin(session)) return homeFor(session);
  if (next.startsWith("/designer") && !isDesigner(session)) return homeFor(session);
  if (/^\/(account|order\/)/.test(next) && isDesigner(session)) return homeFor(session);
  return next;
}

export function goToLogin() {
  const here = `${window.location.pathname}${window.location.search}`;
  window.location.replace(`/login?next=${encodeURIComponent(here)}`);
}

/** Calls the API as the signed-in user, if there is one. Pass blob: true to download a private file. */
export async function apiRequest(path, { blob = false, headers, ...options } = {}) {
  const session = getSession();
  const isForm = options.body instanceof FormData;
  const response = await fetch(`${API_BASE}${path}`, {
    ...options,
    headers: {
      ...(options.body && !isForm ? { "Content-Type": "application/json" } : {}),
      ...(session ? { Authorization: `Bearer ${session.token}` } : {}),
      ...(orderToken ? { "X-Order-Token": orderToken } : {}),
      ...headers,
    },
  });
  if (response.ok && blob) return response.blob();
  const text = await response.text();
  let result;
  try { result = text ? JSON.parse(text) : null; } catch { result = text; }
  if (!response.ok) {
    const validation = result?.errors ? Object.values(result.errors).flat().join(" ") : "";
    const fallback = response.status === 429 ? "Too many attempts. Please wait a few minutes and try again."
      : response.status === 403 ? "Your account does not have access to this."
        : response.status === 401 ? "Your session has ended. Please sign in again."
          : `Request failed (${response.status})`;
    const error = new Error((typeof result === "string" && !result.trimStart().startsWith("<") && response.status < 500 ? result : "")
      || validation || result?.detail || result?.title || result?.message || fallback);
    error.status = response.status;
    throw error;
  }
  return result;
}

/** Saves a downloaded file under the given name. */
export function saveFile(blob, name) {
  const url = URL.createObjectURL(blob);
  const link = document.createElement("a");
  link.href = url;
  link.download = name;
  link.click();
  window.setTimeout(() => URL.revokeObjectURL(url), 10000);
}

export const fileUrl = (url) => (url?.startsWith("http") ? url : `${API_BASE}${url}`);

export async function signOut() {
  await apiRequest("/api/v1/auth/logout", { method: "POST" }).catch(() => {});
  clearSession();
  window.location.assign("/login");
}

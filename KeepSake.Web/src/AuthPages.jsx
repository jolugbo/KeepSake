import { useEffect, useState } from "react";
import { Shell } from "./Storefront.jsx";
import { apiRequest, destinationFor, getSession, saveSession } from "./session.js";
import "./account.css";

const query = () => new URLSearchParams(window.location.search);
const withNext = (path) => {
  const next = query().get("next");
  return next ? `${path}?next=${encodeURIComponent(next)}` : path;
};

function AuthCard({ kicker, title, intro, children }) {
  return <Shell><main className="auth-page"><section className="auth-card">
    <p className="store-kicker">{kicker}</p><h1>{title}</h1>{intro && <p className="auth-intro">{intro}</p>}{children}
  </section></main></Shell>;
}

/** Runs a form's request and keeps its busy and error state. */
function useSubmit(action) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const submit = async (event) => {
    event.preventDefault();
    setBusy(true);
    setError("");
    try { await action(Object.fromEntries(new FormData(event.currentTarget))); }
    catch (requestError) { setError(requestError.message); }
    finally { setBusy(false); }
  };
  return { busy, error, setError, submit };
}

const Alert = ({ children }) => children ? <div className="store-alert" role="alert">{children}</div> : null;

function useSkipWhenSignedIn() {
  useEffect(() => {
    const session = getSession();
    if (session) window.location.replace(destinationFor(session, query().get("next")));
  }, []);
}

export function LoginPage() {
  useSkipWhenSignedIn();
  const { busy, error, submit } = useSubmit(async ({ email, password }) => {
    const session = saveSession(await apiRequest("/api/v1/auth/login", { method: "POST", body: JSON.stringify({ email: email.trim(), password }) }));
    window.location.assign(destinationFor(session, query().get("next")));
  });
  return <AuthCard kicker="WELCOME BACK" title="Sign in." intro="Customers, designers and the DearMemory team all sign in here. You’ll go straight to your own workspace.">
    <form onSubmit={submit}>
      <Alert>{error}</Alert>
      <label>Email address<input name="email" type="email" autoComplete="username" required autoFocus /></label>
      <label>Password<input name="password" type="password" autoComplete="current-password" required /></label>
      <button className="store-button" disabled={busy}>{busy ? "Signing in…" : "Sign in"}</button>
    </form>
    <p className="auth-links"><a href="/forgot-password">Forgot your password?</a><a href={withNext("/register")}>Create an account</a></p>
  </AuthCard>;
}

export function RegisterPage() {
  useSkipWhenSignedIn();
  const { busy, error, submit } = useSubmit(async ({ fullName, email, password, role }) => {
    const session = saveSession(await apiRequest("/api/v1/auth/register", { method: "POST", body: JSON.stringify({ fullName, email: email.trim(), password, role }) }));
    window.location.assign(destinationFor(session, query().get("next")));
  });
  return <AuthCard kicker="YOUR KEEPSAKES IN ONE PLACE" title="Create an account." intro="Follow your orders, pay a balance and approve your proofs. Use the email address you ordered with.">
    <form onSubmit={submit}>
      <Alert>{error}</Alert>
      <label>Full name<input name="fullName" autoComplete="name" maxLength="200" required autoFocus /></label>
      <label>Email address<input name="email" type="email" autoComplete="username" maxLength="254" required /></label>
      <PasswordField />
      <fieldset><legend>I am</legend>
        <label><input type="radio" name="role" value="Owner" defaultChecked /> Celebrating my own event or trip</label>
        <label><input type="radio" name="role" value="Guest" /> A guest ordering a keepsake</label>
      </fieldset>
      <button className="store-button" disabled={busy}>{busy ? "Creating your account…" : "Create account"}</button>
    </form>
    <p className="auth-links"><a href={withNext("/login")}>I already have an account</a></p>
  </AuthCard>;
}

export function PasswordField({ label = "Password", name = "password" }) {
  return <label>{label}<input name={name} type="password" autoComplete="new-password" minLength="8" required /><small>At least 8 characters, with a capital letter, a small letter and a number.</small></label>;
}

export function ForgotPasswordPage() {
  const [sent, setSent] = useState("");
  const { busy, error, submit } = useSubmit(async ({ email }) => {
    const result = await apiRequest("/api/v1/auth/forgot-password", { method: "POST", body: JSON.stringify({ email: email.trim() }) });
    setSent(result.message);
  });
  return <AuthCard kicker="IT HAPPENS" title="Reset your password." intro={sent ? "" : "Enter your email address and we’ll send you a link to choose a new one."}>
    {sent ? <p className="auth-success" role="status">{sent} It can take a minute. Check your spam folder too.</p> : <form onSubmit={submit}>
      <Alert>{error}</Alert>
      <label>Email address<input name="email" type="email" autoComplete="username" required autoFocus /></label>
      <button className="store-button" disabled={busy}>{busy ? "Sending…" : "Send reset link"}</button>
    </form>}
    <p className="auth-links"><a href="/login">Back to sign in</a></p>
  </AuthCard>;
}

export function ResetPasswordPage() {
  const invited = query().get("invite") === "1";
  const [done, setDone] = useState(false);
  const { busy, error, submit } = useSubmit(async ({ password }) => {
    await apiRequest("/api/v1/auth/reset-password", { method: "POST", body: JSON.stringify({ email: query().get("email"), token: query().get("token"), password }) });
    setDone(true);
  });
  return <AuthCard kicker="ALMOST THERE" title={invited ? "Set your password." : "Choose a new password."} intro={invited && !done ? `You’ll sign in with ${query().get("email")}.` : ""}>
    {done ? <><p className="auth-success" role="status">{invited ? "Your password is set." : "Your password was changed."}</p><a className="store-button" href="/login">Sign in</a></> : <form onSubmit={submit}>
      <Alert>{error}</Alert>
      <PasswordField label={invited ? "Password" : "New password"} />
      <button className="store-button" disabled={busy}>{busy ? "Saving…" : invited ? "Set password" : "Save new password"}</button>
    </form>}
    <p className="auth-links"><a href="/forgot-password">Request another link</a></p>
  </AuthCard>;
}

export function VerifyEmailPage() {
  const [state, setState] = useState({ busy: false, error: "", linked: null });
  // Confirming takes a click, so an email scanner that opens links cannot confirm an address by itself.
  const confirm = async () => {
    setState({ busy: true, error: "", linked: null });
    try {
      const result = await apiRequest("/api/v1/auth/verify-email", { method: "POST", body: JSON.stringify({ userId: query().get("user"), token: query().get("token") }) });
      const session = getSession();
      if (session) saveSession({ ...session, emailConfirmed: true });
      setState({ busy: false, error: "", linked: result.linkedOrders });
    } catch (requestError) { setState({ busy: false, error: requestError.message, linked: null }); }
  };
  const { busy, error, linked } = state;
  return <AuthCard kicker="YOUR EMAIL ADDRESS" title={linked === null ? "Confirm your email." : "Email confirmed."}>
    <Alert>{error}</Alert>
    {linked === null ? <button className="store-button" type="button" disabled={busy} onClick={confirm}>{busy ? "Confirming…" : "Confirm my email"}</button> : <>
      <p className="auth-success" role="status">{linked > 0 ? `Thank you. We added ${linked} earlier ${linked === 1 ? "order" : "orders"} to your account.` : "Thank you. Your address is confirmed."}</p>
      <a className="store-button" href="/login">Continue to your account</a></>}
  </AuthCard>;
}

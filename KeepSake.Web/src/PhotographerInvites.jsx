import { useCallback, useEffect, useState } from "react";
import { apiRequest } from "./session.js";

const date = (value) => new Date(value).toLocaleDateString("en-GB", { dateStyle: "medium" });

/** Lets the owner give a photographer a private upload link, by email or by copying it. */
export default function PhotographerInvites({ scope, id }) {
  const [open, setOpen] = useState(false);
  const [invites, setInvites] = useState([]);
  const [link, setLink] = useState(null);
  const [state, setState] = useState({ error: "", notice: "", busy: false });
  const load = useCallback(() => apiRequest(`/api/v1/photographers/${scope}/${id}`).then(setInvites), [scope, id]);
  const run = async (action) => {
    setState({ error: "", notice: "", busy: true });
    try { setState({ error: "", notice: await action() || "", busy: false }); }
    catch (requestError) { setState({ error: requestError.message, notice: "", busy: false }); }
  };
  useEffect(() => { if (open) run(load); }, [open, load]);

  const invite = (event) => {
    event.preventDefault();
    const form = event.currentTarget;
    run(async () => {
      const result = await apiRequest(`/api/v1/photographers/${scope}/${id}`, { method: "POST", body: JSON.stringify(Object.fromEntries(new FormData(form))) });
      setLink({ id: result.id, name: result.photographerName, url: `${window.location.origin}/photographer-upload?token=${result.uploadToken}` });
      form.reset();
      await load();
      return result.email ? `The link is on its way to ${result.email}. You can also copy it below.` : "The link is ready. Copy it below.";
    });
  };
  const copy = () => navigator.clipboard.writeText(link.url).then(() => setState({ error: "", notice: "Link copied.", busy: false }), () => setState({ error: "Select the link to copy it.", notice: "", busy: false }));
  const turnOff = (item) => window.confirm(`Turn off the link for ${item.photographerName}? The photos already uploaded stay.`) && run(async () => {
    await apiRequest(`/api/v1/photographers/${item.id}`, { method: "DELETE" });
    if (link?.id === item.id) setLink(null);
    await load();
    return "The link is turned off.";
  });
  return <details open={open} onToggle={(event) => { if (event.target === event.currentTarget) setOpen(event.currentTarget.open); }}><summary>Invite your photographer</summary>
    {open && <div className="content-intake">
      <p className="account-muted">Your photographer gets a private page to upload photos here, without an account. They cannot see your other photos.</p>
      <form onSubmit={invite}>
        <label>Photographer’s name<input name="name" maxLength="100" required /></label>
        <label>Email (optional)<input name="email" type="email" maxLength="254" /><small>Leave this empty to send the link yourself, for example on WhatsApp.</small></label>
        <button className="account-button" disabled={state.busy}>Create private link</button></form>
      {state.error && <div className="store-alert" role="alert">{state.error}</div>}{state.notice && <p className="auth-success" role="status">{state.notice}</p>}
      {link && <div className="account-note"><strong>Link for {link.name}</strong><span className="photographer-link">{link.url}</span>
        <button className="account-button" type="button" onClick={copy}>Copy link</button><small>Copy it now. For safety we cannot show it again, but you can always create a new one.</small></div>}
      {invites.length > 0 && <ul className="account-lines">{invites.map((item) => <li key={item.id}><span>{item.photographerName}{item.email ? `, ${item.email}` : ""}<br /><small>{item.uploaded} {item.uploaded === 1 ? "photo" : "photos"} uploaded. {item.expired ? "Expired" : "Works until"} {date(item.expiresAt)}.</small></span>
        <button className="account-button" type="button" disabled={state.busy} onClick={() => turnOff(item)}>{item.expired ? "Remove" : "Turn off"}</button></li>)}</ul>}
    </div>}
  </details>;
}

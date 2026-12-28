import { useEffect, useState } from "react";
import PhotoUploader from "./PhotoUploader.jsx";
import { Shell } from "./Storefront.jsx";
import { apiRequest } from "./session.js";
import "./account.css";

/** The page behind a photographer's private link. It shows what the photos are for, and nothing else about the customer. */
export default function PhotographerPage() {
  const [token] = useState(() => new URLSearchParams(window.location.search).get("token") || "");
  const [job, setJob] = useState(null);
  const [error, setError] = useState("");
  const headers = { "X-Upload-Token": token };
  useEffect(() => {
    apiRequest("/api/v1/photographers/upload", { headers }).then(setJob).catch((requestError) => setError(requestError.message));
  }, []);
  const send = async (form) => {
    await apiRequest("/api/v1/photographers/upload", { method: "POST", body: form, headers });
    setJob((current) => ({ ...current, uploaded: current.uploaded + 1 }));
  };
  return <Shell><main className="store-content account-page">
    <p className="store-kicker">PHOTOGRAPHER UPLOAD</p>
    {error ? <section className="account-card"><h1>We can’t open this link</h1><p className="account-muted">{error}</p></section>
      : !job ? <p className="account-muted">Opening your upload page…</p>
        : <><div className="account-head"><h1>Photos for {job.name}</h1></div>
          <section className="account-card">
            <p className="account-muted">Hello {job.photographerName}. Add your finished photos at full size, in the best quality you have. Only the customer and the DearMemory team see them.</p>
            <PhotoUploader send={send} />
            <p role="status"><strong>{job.uploaded}</strong> of up to {job.limit} photos received. You can close this page and come back with the same link until {new Date(job.expiresAt).toLocaleDateString("en-GB", { dateStyle: "long" })}.</p>
          </section></>}
  </main></Shell>;
}

import { useEffect, useState } from "react";
import { apiRequest } from "./session.js";

/** Proof files are private, so they are fetched with the user's sign-in instead of a public address. */
export default function ProofFile({ proof }) {
  const [url, setUrl] = useState("");
  const [error, setError] = useState("");
  useEffect(() => {
    let active = true;
    let objectUrl = "";
    setUrl("");
    setError("");
    apiRequest(proof.fileUrl, { blob: true }).then((file) => {
      if (!active) return;
      objectUrl = URL.createObjectURL(file);
      setUrl(objectUrl);
    }).catch((requestError) => { if (active) setError(requestError.message); });
    return () => {
      active = false;
      if (objectUrl) URL.revokeObjectURL(objectUrl);
    };
  }, [proof.fileUrl]);
  if (error) return <div className="store-alert" role="alert">{error}</div>;
  if (!url) return <p className="account-muted">Opening proof {proof.revisionNumber}…</p>;
  return <div className="proof-file">
    {proof.isPdf ? <iframe src={url} title={`Proof ${proof.revisionNumber}`} /> : <img src={url} alt={`Proof ${proof.revisionNumber}`} />}
    <a href={url} download={proof.fileName || `proof-${proof.revisionNumber}`}>Download proof {proof.revisionNumber}</a>
  </div>;
}

import { useState } from "react";
import { apiRequest, saveFile } from "./session.js";

const size = (bytes) => bytes < 1024 * 1024 ? `${Math.max(1, Math.round(bytes / 1024))} KB` : `${(bytes / 1024 / 1024).toFixed(1)} MB`;

/** The Word documents a customer sent, for the customer, the designer and admins. Only the customer gets onDeleted. */
export default function WordDocuments({ documents, onDeleted }) {
  const [error, setError] = useState("");
  if (!documents?.length) return null;
  const run = (work) => { setError(""); work().catch((problem) => setError(problem.message)); };
  const download = (item) => run(async () => saveFile(await apiRequest(`/api/v1/photos/documents/${item.id}/file`, { blob: true }), item.fileName));
  const remove = (item) => window.confirm(`Delete ${item.fileName}? The photos we took out of it stay.`) && run(async () => {
    await apiRequest(`/api/v1/photos/documents/${item.id}`, { method: "DELETE" });
    onDeleted(item.id);
  });
  return <div className="word-documents"><h4>Word documents</h4>
    {error && <div className="store-alert" role="alert">{error}</div>}
    <ul>{documents.map((item) => <li key={item.id}><div><strong>{item.fileName}</strong> <small>{size(item.fileSize)}</small>{item.note && <p>{item.note}</p>}</div>
      <div className="word-actions"><button className="account-button" type="button" aria-label={`Download ${item.fileName}`} onClick={() => download(item)}>Download</button>
        {onDeleted && <button className="account-button" type="button" aria-label={`Delete ${item.fileName}`} onClick={() => remove(item)}>Delete</button>}</div></li>)}</ul></div>;
}

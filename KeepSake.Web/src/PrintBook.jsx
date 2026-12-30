import { useState } from "react";

/** Prepares the print PDF of a Travel Book for an admin and keeps what to check before it goes to the printer. */
export function usePrintBook(api) {
  const [progress, setProgress] = useState("");
  const [result, setResult] = useState(null);
  const download = async (id, orderNumber) => {
    setResult(null);
    setProgress("Getting ready…");
    try {
      const book = await api(`/api/v1/admin/travel-books/${id}/print-file`);
      const { downloadPrintPdf } = await import("./travel-book-print.js");
      setResult({ id, checks: await downloadPrintPdf({ ...book, orderNumber }, { onProgress: setProgress }) });
    } finally { setProgress(""); }
  };
  return { download, progress, result };
}

export function PrintChecks({ result }) {
  if (!result) return null;
  const { checks } = result;
  if (!checks.length) return <p className="print-checks" role="status">The print PDF is downloaded. No problems found with photos, text or empty pages.</p>;
  return <div className="print-checks" role="status"><strong>The print PDF is downloaded. Look at {checks.length === 1 ? "this" : `these ${checks.length} things`} before you send it to the printer:</strong>
    <ul>{checks.map((check, index) => <li key={index}>Page {check.page}: {check.text}</li>)}</ul></div>;
}

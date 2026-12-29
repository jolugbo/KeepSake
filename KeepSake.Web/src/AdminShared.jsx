export const money = (value) => new Intl.NumberFormat("en-NG", { style: "currency", currency: "NGN", maximumFractionDigits: 0 }).format(value || 0);
export const date = (value) => value ? new Date(value).toLocaleDateString("en-GB", { day: "2-digit", month: "short", year: "numeric" }) : "—";
export const titleCase = (value) => String(value || "").replace(/([a-z])([A-Z])/g, "$1 $2");

export function PageTitle({ eyebrow, title, description, action }) {
  return <div className="admin-page-title"><div><p>{eyebrow}</p><h1>{title}</h1>{description && <span>{description}</span>}</div>{action}</div>;
}

export function StatusBadge({ value, label }) {
  const klass = ["Completed", "Published", "Approved", "ReadyToPrint", "Sent"].includes(value) ? "positive"
    : ["Cancelled", "Rejected"].includes(value) ? "danger"
      : ["WaitingForContent", "InDesign", "ProofReview", "BalanceDue", "Printing"].includes(value) ? "accent" : "neutral";
  return <span className={`status-chip ${klass}`}>{label || titleCase(value)}</span>;
}

import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import QRCode from "qrcode";
import "./admin.css";
import MotionEffects from "./MotionEffects.jsx";
import NotificationsView from "./AdminNotifications.jsx";
import ProductsView from "./AdminProducts.jsx";
import ProofFile from "./ProofFile.jsx";
import { PageTitle, date, money, titleCase } from "./AdminShared.jsx";
import { apiRequest, clearSession, fileUrl, getSession, goToLogin, homeFor, isAdmin, signOut } from "./session.js";

const NAV_ITEMS = [
  ["overview", "Overview", "◫"],
  ["orders", "Orders", "▤"],
  ["travel-books", "Print queue", "▧"],
  ["events", "Events", "✳"],
  ["users", "Users", "♙"],
  ["pricing", "Products", "◈"],
  ["notifications", "Emails", "✉"],
  ["reports", "Reports", "▥"],
  ["templates", "Site design", "✧"],
];
const LANDING_TEMPLATES = [
  { id: "editorial", name: "The Keepsake Edit", description: "An elegant editorial layout with layered photography and warm storytelling.", image: "https://images.unsplash.com/photo-1519741497674-611481863552?auto=format&fit=crop&w=700&q=75" },
  { id: "gallery", name: "The Celebration Gallery", description: "A cinematic, image-led experience made to put the celebration front and centre.", image: "https://images.unsplash.com/photo-1532712938310-34cb3982ef74?auto=format&fit=crop&w=700&q=75" },
  { id: "journal", name: "The Memory Journal", description: "A thoughtful magazine-inspired design with quiet details and a personal feel.", image: "https://images.unsplash.com/photo-1511285560929-80b456fea0bc?auto=format&fit=crop&w=700&q=75" },
];
const LANDING_THEMES = [
  { id: "light", name: "DearMemory light", description: "White, Navy, Plum and Lilac mist." },
  { id: "dark", name: "DearMemory navy", description: "Navy panels with Orchid highlights." },
  { id: "terracotta", name: "DearMemory lilac", description: "Lilac mist panels with Plum actions." },
];
const ORDER_STATUSES = ["PendingDeposit", "DepositPaid", "BalancePending", "Paid", "InProduction", "ReadyForPrint", "Completed", "Cancelled"];
const EVENT_STATUSES = ["Draft", "Published", "Completed", "Cancelled"];
const ROLES = ["Owner", "Guest", "Designer", "Admin", "SuperAdmin"];
const ROLE_NOTES = {
  Owner: "A customer with their own event or trip. Follows orders and approves proofs and guest photos.",
  Guest: "A customer ordering a keepsake from someone else’s event.",
  Designer: "Opens assigned design jobs, edits their photos and uploads proofs.",
  Admin: "Manages orders, events, products and customers.",
  SuperAdmin: "Everything an Admin can do, and can add or change other admins.",
};
const rolesFor = (isSuperAdmin) => isSuperAdmin ? ROLES : ROLES.filter((role) => !["Admin", "SuperAdmin"].includes(role));

function AdminApp() {
  const [session] = useState(getSession);
  const [section, setSection] = useState("overview");
  const [search, setSearch] = useState("");
  const [statusFilter, setStatusFilter] = useState("");
  const [data, setData] = useState(null);
  const [report, setReport] = useState(null);
  const [range, setRange] = useState({ from: "", to: "" });
  const [notice, setNotice] = useState("");
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  const [eventForm, setEventForm] = useState(null);
  const [addingUser, setAddingUser] = useState(false);
  const [eventTools, setEventTools] = useState(null);
  const [selectedOrder, setSelectedOrder] = useState(null);
  const [siteSettings, setSiteSettings] = useState({ template: "editorial", theme: "light", launchStartDate: "", launchEndDate: "", defaultGuestDiscountPercent: 10 });
  const [savedSiteSettings, setSavedSiteSettings] = useState({ template: "editorial", theme: "light", launchStartDate: "", launchEndDate: "", defaultGuestDiscountPercent: 10 });

  const isSuperAdmin = session?.roles?.includes("SuperAdmin") ?? false;
  const allowed = isAdmin(session);
  const api = useCallback(async (path, options) => {
    try { return await apiRequest(path, options); }
    catch (requestError) {
      if (requestError.status === 401) { clearSession(); goToLogin(); }
      throw requestError;
    }
  }, []);
  useEffect(() => {
    if (!session) goToLogin();
    else if (!allowed) window.location.replace(homeFor(session));
  }, [allowed, session]);

  const latestLoad = useRef(0);
  const openSection = (id) => {
    if (id === section) return;
    setData(null);
    setSearch("");
    setStatusFilter("");
    setSection(id);
  };

  const loadSection = useCallback(async () => {
    if (!allowed) return;
    // A slow answer for a section that was left must not appear in the one now open.
    const id = ++latestLoad.current;
    const show = (value) => { if (latestLoad.current === id) setData(value); };
    setBusy(true);
    setError("");
    try {
      if (section === "overview") {
        const [dashboard, orders, notification] = await Promise.all([
          api("/api/v1/admin/dashboard"),
          api("/api/v1/admin/orders"),
          api("/api/v1/admin/notifications/status"),
        ]);
        show({ dashboard, orders: orders.slice(0, 7), notification });
      } else if (section === "orders") {
        const params = new URLSearchParams();
        if (search.trim()) params.set("search", search.trim());
        if (statusFilter) params.set("status", statusFilter);
        show(await api(`/api/v1/admin/orders?${params}`));
      } else if (section === "travel-books") {
        show(await api("/api/v1/admin/travel-books/print-queue"));
      } else if (section === "events") {
        const params = new URLSearchParams();
        if (search.trim()) params.set("search", search.trim());
        show(await api(`/api/v1/admin/events?${params}`));
      } else if (section === "users") {
        const params = new URLSearchParams();
        if (search.trim()) params.set("search", search.trim());
        show(await api(`/api/v1/admin/users?${params}`));
      } else if (section === "pricing") {
        const [products, settings] = await Promise.all([
          api("/api/v1/admin/pricing"),
          api("/api/v1/admin/site-settings"),
        ]);
        if (!Array.isArray(products)) throw new Error("The pricing service returned an unexpected response.");
        show(products);
        setSiteSettings(settings);
        setSavedSiteSettings(settings);
      } else if (section === "notifications") {
        const [status, messages] = await Promise.all([api("/api/v1/admin/notifications/status"), api("/api/v1/admin/notifications")]);
        show({ status, messages });
      } else if (section === "reports") {
        const params = new URLSearchParams();
        if (range.from) params.set("from", range.from);
        if (range.to) params.set("to", range.to);
        setReport(await api(`/api/v1/admin/reports?${params}`));
      } else if (section === "templates") {
        const settings = await api("/api/v1/admin/site-settings");
        setSiteSettings(settings);
        setSavedSiteSettings(settings);
      }
    } catch (requestError) {
      setError(requestError.message);
    } finally {
      if (latestLoad.current === id) setBusy(false);
    }
  }, [api, range.from, range.to, search, section, allowed, statusFilter]);

  useEffect(() => { loadSection(); }, [loadSection]);
  useEffect(() => {
    if (!allowed) return undefined;
    let active = true;
    api("/api/v1/admin/site-settings")
      .then((settings) => {
        if (active) {
          setSiteSettings(settings);
          setSavedSiteSettings(settings);
        }
      })
      .catch(() => {});
    return () => { active = false; };
  }, [api, allowed]);
  useEffect(() => {
    if (!notice) return undefined;
    const id = window.setTimeout(() => setNotice(""), 4500);
    return () => window.clearTimeout(id);
  }, [notice]);

  const changeOrderStatus = async (order, status) => {
    try {
      const result = await api(`/api/v1/orders/${order.id}/status`, { method: "POST", body: JSON.stringify({ status }) });
      setNotice(result.emailQueued ? "Order updated. The customer’s email is on its way." : "This order already had that status.");
      await loadSection();
      setSelectedOrder((current) => current?.id === order.id ? { ...current, status } : current);
    } catch (requestError) { setError(requestError.message); }
  };

  const saveEvent = async (event) => {
    event.preventDefault();
    const form = eventForm;
    const payload = {
      name: form.name,
      description: form.description || null,
      eventDate: form.eventDate ? new Date(form.eventDate).toISOString() : new Date().toISOString(),
      contentDeadline: form.contentDeadline ? new Date(form.contentDeadline).toISOString() : null,
      proofDeadline: form.proofDeadline ? new Date(form.proofDeadline).toISOString() : null,
      guestDiscountPercent: Number(form.guestDiscountPercent || 0),
      status: Number(form.status || 0),
      ownerEmail: form.ownerEmail?.trim() || null,
    };
    try {
      await api(form.id ? `/api/v1/admin/events/${form.id}` : "/api/v1/admin/events", {
        method: form.id ? "PUT" : "POST",
        body: JSON.stringify(payload),
      });
      setEventForm(null);
      setNotice(form.id ? "Event updated." : "Event created.");
      await loadSection();
    } catch (requestError) { setError(requestError.message); }
  };

  const setUserRole = async (user, role) => {
    try {
      await api(`/api/v1/admin/users/${encodeURIComponent(user.id)}/roles`, { method: "POST", body: JSON.stringify({ role }) });
      setNotice(`Role updated for ${user.email}.`);
      await loadSection();
    } catch (requestError) { setError(requestError.message); }
  };

  const addUser = async (values) => {
    const user = await api("/api/v1/admin/users", { method: "POST", body: JSON.stringify(values) });
    setAddingUser(false);
    setNotice(`${user.fullName} was added. The email to set a password is on its way to ${user.email}.`);
    await loadSection();
  };

  const resendInvitation = async (user) => {
    try {
      await api(`/api/v1/admin/users/${encodeURIComponent(user.id)}/invitation`, { method: "POST" });
      setNotice(`A new invitation is on its way to ${user.email}.`);
    } catch (requestError) { setError(requestError.message); }
  };

  const saveSiteSettings = async () => {
    try {
      const settings = await api("/api/v1/admin/site-settings", {
        method: "PUT",
        body: JSON.stringify(siteSettings),
      });
      setSiteSettings(settings);
      setSavedSiteSettings(settings);
      setNotice("Brand, launch and guest-discount settings have been saved.");
    } catch (requestError) { setError(requestError.message); }
  };

  if (!allowed) return null;

  return (
    <div className="admin-shell" data-motion-root>
      <MotionEffects />
      <aside className="admin-sidebar">
        <a className="admin-brand" href="/" aria-label="DearMemory home"><img src="/brand/dearmemory-logo-primary.svg" alt="DearMemory" /></a>
        <div className="admin-sidebar-label">WORKSPACE</div>
        <nav className="admin-nav">
          {NAV_ITEMS.map(([id, label, icon]) => (
            <button key={id} className={section === id ? "active" : ""} onClick={() => openSection(id)}>
              <span className="admin-nav-icon">{icon}</span>{label}
              {id === "orders" && data?.dashboard?.pendingOrders > 0 && <span className="nav-count">{data.dashboard.pendingOrders}</span>}
            </button>
          ))}
        </nav>
        <div className="admin-sidebar-bottom">
          <div className="admin-user-avatar">{session.email?.slice(0, 1).toUpperCase()}</div>
          <div className="admin-user-info"><strong>{session.email}</strong><span>{session.roles.includes("SuperAdmin") ? "Super admin" : "Administrator"}</span></div>
          <button className="logout-button" type="button" onClick={signOut} title="Sign out" aria-label="Sign out">Sign out <span aria-hidden="true">↗</span></button>
        </div>
      </aside>

      <main className="admin-main">
        <header className="admin-topbar">
          <div className="admin-breadcrumb"><a href="/">DearMemory</a><span>/</span><strong>{NAV_ITEMS.find((item) => item[0] === section)?.[1]}</strong></div>
          <div className="admin-top-actions"><span className="admin-env-pill"><i /> Live workspace</span><a href="/" className="view-site-link">View site ↗</a></div>
        </header>
        <div className="admin-content">
          {(error || notice) && <div className={`admin-alert ${error ? "error" : "success"}`} role="status">{error || notice}<button onClick={() => { setError(""); setNotice(""); }}>×</button></div>}
          {busy && <div className="admin-loading"><span /> Loading workspace data…</div>}
          {section === "overview" && <Overview data={data} onOrders={() => openSection("orders")} onEmails={() => openSection("notifications")} onOrder={setSelectedOrder} />}
          {section === "orders" && <OrdersView data={data} search={search} setSearch={setSearch} statusFilter={statusFilter} setStatusFilter={setStatusFilter} onRefresh={loadSection} onStatus={changeOrderStatus} onOrder={setSelectedOrder} />}
          {section === "travel-books" && <TravelBookPrintQueue data={data} api={api} />}
          {section === "events" && <EventsView data={data} search={search} setSearch={setSearch} onCreate={() => setEventForm({ name: "", description: "", eventDate: "", contentDeadline: "", proofDeadline: "", guestDiscountPercent: Number(siteSettings.defaultGuestDiscountPercent ?? 10), ownerEmail: "", status: "0" })} onEdit={(item) => setEventForm({ ...item, eventDate: localDateTime(item.eventDate), contentDeadline: localDateTime(item.contentDeadline), proofDeadline: localDateTime(item.proofDeadline), guestDiscountPercent: item.guestDiscountPercent ?? 10, status: String(item.status) })} onTools={setEventTools} />}
          {section === "users" && <UsersView data={data} search={search} setSearch={setSearch} isSuperAdmin={isSuperAdmin} onRole={setUserRole} onAdd={() => setAddingUser(true)} onResend={resendInvitation} />}
          {section === "pricing" && <ProductsView data={data} loading={busy} loadError={error} api={api} onSaved={async (name) => { setNotice(`${name} saved.`); await loadSection(); }} settings={siteSettings} setSettings={setSiteSettings} saved={savedSiteSettings} onSaveSettings={saveSiteSettings} />}
          {section === "notifications" && <NotificationsView data={data} api={api} onRefresh={loadSection} onNotice={setNotice} />}
          {section === "reports" && <ReportsView report={report} range={range} setRange={setRange} />}
          {section === "templates" && <SiteDesignView settings={siteSettings} setSettings={setSiteSettings} saved={savedSiteSettings} onSave={saveSiteSettings} />}
        </div>
      </main>

      {eventForm && <EventModal form={eventForm} setForm={setEventForm} onSubmit={saveEvent} onClose={() => setEventForm(null)} />}
      {addingUser && <UserModal isSuperAdmin={isSuperAdmin} onSave={addUser} onClose={() => setAddingUser(false)} />}
      {eventTools && <EventGuestToolsModal event={eventTools} api={api} onClose={() => setEventTools(null)} />}
      {selectedOrder && <OrderModal order={selectedOrder} api={api} onChanged={loadSection} onClose={() => setSelectedOrder(null)} onStatus={changeOrderStatus} />}
    </div>
  );
}

function localDateTime(value) {
  if (!value) return "";
  const d = new Date(value);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}T${String(d.getHours()).padStart(2, "0")}:${String(d.getMinutes()).padStart(2, "0")}`;
}

function Overview({ data, onOrders, onEmails, onOrder }) {
  if (!data) return <PageTitle eyebrow="YOUR DEARMEMORY STUDIO" title={`Good ${new Date().getHours() < 12 ? "morning" : new Date().getHours() < 17 ? "afternoon" : "evening"}.`} description="Your workspace is getting ready." />;
  const metrics = [
    ["Recorded revenue", money(data.dashboard.recordedRevenue), "Verified successful payment records"],
    ["All orders", data.dashboard.totalOrders, `${data.dashboard.pendingOrders} need attention`],
    ["Published events", data.dashboard.activeEvents, "Guest pages currently active"],
    ["Registered users", data.dashboard.totalUsers, `${data.dashboard.completedOrders} completed orders`],
  ];
  return <>
    <PageTitle eyebrow="YOUR DEARMEMORY STUDIO" title={`Good ${new Date().getHours() < 12 ? "morning" : new Date().getHours() < 17 ? "afternoon" : "evening"}.`} description="A clear view of the moments and orders in motion." action={<button className="admin-primary-button compact" onClick={onOrders}>Review orders <span>→</span></button>} />
    <div className="admin-metric-grid">{metrics.map(([label, value, note]) => <article className="admin-metric" key={label}><span>{label}</span><strong>{value}</strong><small>{note}</small></article>)}</div>
    <div className="admin-overview-grid">
      <section className="admin-panel">
        <div className="panel-heading"><div><p>THE LATEST</p><h2>Recent orders</h2></div><button className="admin-link-button" onClick={onOrders}>All orders <span>→</span></button></div>
        <OrderTable orders={data.orders} onStatus={() => {}} onOrder={onOrder} compact />
      </section>
      <section className="admin-panel notification-panel">
        <div className="panel-heading"><div><p>DELIVERY CHECK</p><h2>Email notifications</h2></div><span className={`status-chip ${data.notification.configured && !data.notification.failed ? "positive" : "warning"}`}>{!data.notification.configured ? "Needs setup" : data.notification.failed ? "Check failures" : "Ready"}</span></div>
        <div className="notification-illustration">✉</div>
        <h3>{data.notification.message}</h3>
        <button className="admin-link-button" onClick={onEmails}>See all emails <span>→</span></button>
      </section>
    </div>
    <div className="admin-footnote">Revenue shown is based on successful payment records in KeepSake. It is not Paystack settlement reconciliation.</div>
  </>;
}

function SiteDesignView({ settings, setSettings, saved, onSave }) {
  const isDirty = settings.template !== saved.template || settings.theme !== saved.theme;
  return <>
    <PageTitle eyebrow="DEARMEMORY BRAND SYSTEM" title="Site design" description="The DearMemory identity is applied across the storefront, guest pages, editor and admin." action={<button className="admin-primary-button compact" onClick={onSave} disabled={!isDirty}>Save site design <span>↗</span></button>} />
    <section className="admin-panel template-settings-panel">
      <div className="panel-heading"><div><p>01 / CHOOSE A LAYOUT</p><h2>Landing page templates</h2></div><span className="status-chip positive">3 layouts · DearMemory palette</span></div>
      <div className="template-choice-grid">{LANDING_TEMPLATES.map((template) => <button type="button" className={`template-choice ${settings.template === template.id ? "selected" : ""}`} key={template.id} onClick={() => setSettings({ ...settings, template: template.id })} aria-pressed={settings.template === template.id}>
        <span className={`template-preview template-preview-${template.id}`}><img src={template.image} alt="" /><i /><b>keepsake.</b><small>{template.name}</small></span>
        <span className="template-choice-copy"><strong>{template.name}</strong><small>{template.description}</small></span>
        <span className="template-radio" aria-hidden="true">{settings.template === template.id ? "✓" : ""}</span>
      </button>)}</div>
    </section>
    <section className="admin-panel brand-reference-panel">
      <div className="panel-heading"><div><p>02 / BRAND REFERENCE</p><h2>DearMemory palette</h2></div><span className="status-chip neutral">Default system</span></div>
      <div className="brand-swatches">{[["Navy", "#1F2A4D"], ["Plum", "#8A3F7A"], ["Orchid", "#C894BC"], ["Ink", "#121A33"], ["Ash", "#5B6378"], ["Lilac mist", "#F4EEF3"]].map(([name, value]) => <div key={name}><i style={{ backgroundColor: value }} /><span><strong>{name}</strong><small>{value}</small></span></div>)}</div>
      <p className="admin-footnote">Alegreya headings · Fira Sans body text and controls.</p>
    </section>
    <section className="admin-panel theme-settings-panel">
      <div className="panel-heading"><div><p>02 / SET THE MOOD</p><h2>Colour themes</h2></div><span className="status-chip neutral">Applies across the selected design</span></div>
      <div className="theme-choice-grid">{LANDING_THEMES.map((theme) => <button type="button" className={`theme-choice theme-option-${theme.id} ${settings.theme === theme.id ? "selected" : ""}`} key={theme.id} onClick={() => setSettings({ ...settings, theme: theme.id })} aria-pressed={settings.theme === theme.id}>
        <span className="theme-swatches"><i /><i /><i /><i /></span><strong>{theme.name}</strong><small>{theme.description}</small>
      </button>)}</div>
    </section>
    <div className="design-publish-note"><span>✧</span><p><strong>{isDirty ? "Your changes are ready to publish." : "Your published landing page is up to date."}</strong><small>Visitors see the published design after the next page load. You can change the layout and theme at any time.</small></p>{isDirty && <button className="admin-primary-button compact" onClick={onSave}>Publish now <span>→</span></button>}</div>
  </>;
}

function SearchBox({ value, onChange, placeholder = "Search..." }) {
  return <label className="admin-search"><span>⌕</span><input value={value} onChange={(event) => onChange(event.target.value)} placeholder={placeholder} /></label>;
}

function StatusBadge({ value }) {
  const normalized = String(value || "").toLowerCase();
  const klass = ["completed", "paid", "published", "approved"].includes(normalized) ? "positive"
    : ["cancelled", "rejected"].includes(normalized) ? "danger"
      : ["inproduction", "readyforprint", "depositpaid", "balancepending"].includes(normalized) ? "accent" : "neutral";
  return <span className={`status-chip ${klass}`}>{titleCase(value)}</span>;
}

function OrderTable({ orders, onStatus, onOrder, compact = false }) {
  if (!orders) return null;
  if (!orders.length) return <div className="admin-empty"><span>▤</span><strong>No orders to show yet</strong><p>Orders will appear here as soon as customers place them.</p></div>;
  return <div className="admin-table-wrap"><table className="admin-table"><thead><tr><th>ORDER</th><th>CUSTOMER</th><th>DATE</th><th>AMOUNT</th><th>STATUS</th>{!compact && <th />}</tr></thead><tbody>
    {orders.map((order) => <tr key={order.id} onClick={() => onOrder(order)} className="clickable-row">
      <td><strong className="order-number">{order.orderNumber}</strong><small>{order.items?.length || 0} items</small></td>
      <td><strong>{order.customerName || "Customer"}</strong><small>{order.customerEmail || order.customerId}</small></td>
      <td>{date(order.createdAt)}</td><td className="table-money">{money(order.totalAmount)}</td>
      <td onClick={(event) => event.stopPropagation()}>{compact ? <StatusBadge value={ORDER_STATUSES[order.status] || order.status} /> :
        <select className="status-select" value={order.status} onChange={(event) => onStatus(order, Number(event.target.value))}>{ORDER_STATUSES.map((status, index) => <option value={index} key={status}>{titleCase(status)}</option>)}</select>}</td>
      {!compact && <td><button className="row-arrow" onClick={() => onOrder(order)}>↗</button></td>}
    </tr>)}
  </tbody></table></div>;
}

function OrdersView({ data, search, setSearch, statusFilter, setStatusFilter, onStatus, onOrder }) {
  return <>
    <PageTitle eyebrow="ORDER DESK" title="Orders" description="Follow every keepsake from first deposit to finished order." />
    <div className="admin-toolbar"><SearchBox value={search} onChange={setSearch} placeholder="Search order number or customer…" /><select className="admin-filter" value={statusFilter} onChange={(event) => setStatusFilter(event.target.value)}><option value="">All statuses</option>{ORDER_STATUSES.map((status, index) => <option key={status} value={index}>{titleCase(status)}</option>)}</select><span className="results-count">{data?.length ?? 0} orders</span></div>
    <section className="admin-panel table-panel"><OrderTable orders={data} onStatus={onStatus} onOrder={onOrder} /></section>
    <p className="admin-footnote">Changing an order’s status emails the customer. Payments shown were verified with Paystack.</p>
  </>;
}

function TravelBookPrintQueue({ data, api }) {
  const [downloading, setDownloading] = useState("");
  const [error, setError] = useState("");
  const download = async (id) => {
    setDownloading(id);
    setError("");
    try {
      const book = await api(`/api/v1/admin/travel-books/${id}/print-file`);
      const { downloadTravelBookPdf } = await import("./travel-book-export.js");
      await downloadTravelBookPdf(book);
    } catch (requestError) { setError(requestError.message); }
    finally { setDownloading(""); }
  };
  return <>
    <PageTitle eyebrow="CUSTOMER-DESIGNED KEEPSAKES" title="Travel Book print queue" description="Books customers have submitted for hardcopy production review." />
    <div className="travel-print-spec-banner"><strong>DearMemory launch print brief</strong><span>A4 portrait only · 8.25 × 11.85 in trim · 1 mm bleed and safe margin · CMYK PDF or CorelDRAW · 1200 dpi artwork requirement</span><small>Downloaded editor PDFs are RGB raster handoff previews, not validated CMYK/1200 dpi files. The printer must complete and approve prepress conversion.</small></div>
    {error && <div className="admin-alert error" role="alert">{error}</div>}
    <section className="print-queue-grid">{(data || []).map((book) => <article className="admin-panel print-queue-card" key={book.id}>
      <div><p>{book.orderNumber}</p><h2>{book.title}</h2><span>{book.pageCount} pages · {titleCase(book.templateName)} template</span></div>
      <div><strong>{book.customerName}</strong><a href={`mailto:${encodeURIComponent(book.customerEmail)}`}>{book.customerEmail}</a></div>
      <div className="print-queue-status"><span>Submitted for print</span><small>{date(book.submittedAt)} · {book.pageCountSaved}/{book.pageCount} pages saved</small><button className="admin-secondary-button" disabled={downloading === book.id} onClick={() => download(book.id)}>{downloading === book.id ? "Preparing PDF…" : "Download print PDF ↓"}</button></div>
    </article>)}{data?.length === 0 && <div className="admin-panel admin-empty"><strong>No Travel Books in the print queue</strong><p>Customer submissions will appear here.</p></div>}</section>
    <p className="admin-footnote">The queue records customer submission and sends them an email confirmation. It does not yet send files to a printer or handle shipping.</p>
  </>;
}

function EventsView({ data, search, setSearch, onCreate, onEdit, onTools }) {
  return <>
    <PageTitle eyebrow="CELEBRATIONS IN MOTION" title="Events" description="Manage event details and the guest pages connected to orders." action={<button className="admin-primary-button compact" onClick={onCreate}>Add event <span>＋</span></button>} />
    <div className="admin-toolbar"><SearchBox value={search} onChange={setSearch} placeholder="Search event or guest code…" /><span className="results-count">{data?.length ?? 0} events</span></div>
    <section className="admin-panel table-panel"><div className="admin-table-wrap"><table className="admin-table"><thead><tr><th>EVENT</th><th>OWNER</th><th>EVENT DATE</th><th>ORDERS / PHOTOS</th><th>GUEST DISCOUNT</th><th>STATUS</th><th /></tr></thead><tbody>
      {(data || []).map((item) => <tr key={item.id}><td><strong>{item.name}</strong><small>{item.description || "No description"}</small></td><td><strong>{item.ownerName}</strong><small>{item.ownerEmail || item.ownerId}</small></td><td>{date(item.eventDate)}</td><td>{item.orderCount} orders <span className="muted-separator">/</span> {item.photoCount} photos</td><td>{Number(item.guestDiscountPercent || 0)}%</td><td><StatusBadge value={EVENT_STATUSES[item.status] || item.status} /></td><td><button className="row-action" onClick={() => onTools(item)}>Guest tools</button> <button className="row-action" onClick={() => onEdit(item)}>Edit</button></td></tr>)}
    </tbody></table>{data?.length === 0 && <div className="admin-empty"><strong>No events found</strong><p>Create an event to get started.</p></div>}</div></section>
    <p className="admin-footnote">Publish an event to activate its guest page. Guest tools provide the shareable QR code and photo moderation queue.</p>
  </>;
}

function UsersView({ data, search, setSearch, isSuperAdmin, onRole, onAdd, onResend }) {
  return <>
    <PageTitle eyebrow="PEOPLE & PERMISSIONS" title="Users" description="See who is on the platform and manage access deliberately." action={<button className="admin-primary-button compact" onClick={onAdd}>Add user <span>＋</span></button>} />
    <div className="admin-toolbar"><SearchBox value={search} onChange={setSearch} placeholder="Search name or email…" /><span className="results-count">{data?.length ?? 0} users</span></div>
    <section className="admin-panel table-panel"><div className="admin-table-wrap"><table className="admin-table"><thead><tr><th>PERSON</th><th>EMAIL</th><th>ROLE</th><th>ACCESS</th></tr></thead><tbody>
      {(data || []).map((user) => {
        const role = user.roles?.[0] || "Guest";
        const canManageRole = isSuperAdmin || !["Admin", "SuperAdmin"].includes(role);
        // A protected role stays visible to an Admin, who cannot change it.
        const roleOptions = canManageRole ? rolesFor(isSuperAdmin) : [role];
        return <tr key={user.id}><td><span className="person-cell"><span className="person-avatar">{user.fullName?.slice(0, 1)?.toUpperCase() || "?"}</span><strong>{user.fullName || "Unnamed user"}</strong></span></td><td>{user.email}</td><td>
          <select className="role-select" value={role} disabled={!canManageRole} onChange={(event) => onRole(user, event.target.value)}>{roleOptions.map((option) => <option key={option}>{option}</option>)}</select>
        </td><td><span className={`access-indicator ${canManageRole && !user.invited ? "active" : ""}`} />{user.invited ? "Invited, no password yet" : canManageRole ? "Active" : "Protected role"}
          {user.invited && canManageRole && <> <button className="row-action" onClick={() => onResend(user)}>Resend invitation</button></>}</td></tr>;
      })}
    </tbody></table>{data?.length === 0 && <div className="admin-empty"><strong>No matching users</strong><p>Try a different search.</p></div>}</div></section>
    <p className="admin-footnote">{isSuperAdmin ? "SuperAdmins can assign elevated roles. A role change signs the person out and emails them; the new access applies when they sign in again." : "Only a SuperAdmin can grant or change Admin and SuperAdmin access."}</p>
  </>;
}

function UserModal({ isSuperAdmin, onSave, onClose }) {
  const [role, setRole] = useState("Owner");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const submit = async (event) => {
    event.preventDefault();
    const { fullName, email } = Object.fromEntries(new FormData(event.currentTarget));
    setBusy(true);
    setError("");
    try { await onSave({ fullName: fullName.trim(), email: email.trim(), role }); }
    catch (requestError) { setError(requestError.message); setBusy(false); }
  };
  return <div className="modal-backdrop" onMouseDown={(event) => { if (event.target === event.currentTarget && !busy) onClose(); }}><form className="admin-modal user-modal" onSubmit={submit}>
    <div className="modal-head"><div><p>PEOPLE & PERMISSIONS</p><h2>Add a user</h2></div><button type="button" className="modal-close" aria-label="Close" onClick={onClose}>×</button></div>
    {error && <div className="admin-alert error" role="alert">{error}</div>}
    <label>Full name<input name="fullName" required maxLength="200" autoFocus /></label>
    <label>Email address<input name="email" type="email" required maxLength="254" /><small>We’ll email them a link to set their own password. It works for 24 hours, and you can send another from the list.</small></label>
    <label>User type<select value={role} onChange={(event) => setRole(event.target.value)}>{rolesFor(isSuperAdmin).map((option) => <option value={option} key={option}>{titleCase(option)}</option>)}</select><small>{ROLE_NOTES[role]}</small></label>
    <div className="modal-actions"><button type="button" className="admin-secondary-button" onClick={onClose}>Cancel</button><button className="admin-primary-button" disabled={busy}>{busy ? "Adding…" : "Add user"} <span>→</span></button></div>
  </form></div>;
}

function ReportsView({ report, range, setRange }) {
  const maxRevenue = Math.max(1, ...(report?.monthlyRecordedRevenue || []).map((month) => month.recordedRevenue));
  const monthLabels = useMemo(() => report?.monthlyRecordedRevenue?.map((month) => new Date(month.year, month.month - 1).toLocaleDateString("en", { month: "short", year: "2-digit" })) || [], [report]);
  return <>
    <PageTitle eyebrow="A SIMPLE VIEW OF THE BUSINESS" title="Reports" description="Operational totals from KeepSake records for the selected period." />
    <div className="report-filters"><label>From<input type="date" value={range.from} onChange={(event) => setRange({ ...range, from: event.target.value })} /></label><label>To<input type="date" value={range.to} onChange={(event) => setRange({ ...range, to: event.target.value })} /></label><span>Report refreshes when dates change.</span></div>
    {!report ? <div className="admin-panel admin-empty"><strong>Loading report…</strong></div> : <>
      <div className="admin-metric-grid report-metrics"><article className="admin-metric"><span>Recorded revenue</span><strong>{money(report.recordedRevenue)}</strong><small>Successful payment records</small></article><article className="admin-metric"><span>Orders in period</span><strong>{report.orderCount}</strong><small>{date(report.from)} – {date(report.to)}</small></article><article className="admin-metric"><span>Product lines</span><strong>{report.products.reduce((n, item) => n + item.quantity, 0)}</strong><small>Items in order lines</small></article></div>
      <div className="report-grid">
        <section className="admin-panel"><div className="panel-heading"><div><p>PAYMENTS BY MONTH</p><h2>Recorded revenue</h2></div></div>
          {report.monthlyRecordedRevenue.length ? <div className="bar-chart">{report.monthlyRecordedRevenue.map((month, index) => <div className="bar-column" key={`${month.year}-${month.month}`}><span className="bar-value">{money(month.recordedRevenue)}</span><div className="bar-track"><i style={{ height: `${Math.max(4, month.recordedRevenue / maxRevenue * 100)}%` }} /></div><small>{monthLabels[index]}</small></div>)}</div> : <div className="chart-empty">No successful payment records in this range.</div>}
        </section>
        <section className="admin-panel"><div className="panel-heading"><div><p>ORDER PIPELINE</p><h2>Status breakdown</h2></div></div>
          <div className="status-report">{report.statuses.map((item) => <div key={item.status}><span>{titleCase(item.status)}</span><strong>{item.count}</strong></div>)}{!report.statuses.length && <div className="chart-empty">No orders in this range.</div>}</div>
        </section>
      </div>
      <section className="admin-panel product-report"><div className="panel-heading"><div><p>WHAT CUSTOMERS CHOOSE</p><h2>Product volume</h2></div></div>{report.products.length ? report.products.map((item) => <div className="product-volume" key={item.product}><span>{item.product}</span><div><i style={{ width: `${Math.max(3, item.quantity / Math.max(1, ...report.products.map((x) => x.quantity)) * 100)}%` }} /></div><strong>{item.quantity}</strong></div>) : <div className="chart-empty">No product sales in this range.</div>}</section>
      <p className="admin-footnote">{report.revenueNote} Reports exclude payout reports and spreadsheet exports.</p>
    </>}
  </>;
}

function EventModal({ form, setForm, onSubmit, onClose }) {
  const update = (key, value) => setForm({ ...form, [key]: value });
  return <div className="modal-backdrop" onMouseDown={(event) => { if (event.target === event.currentTarget) onClose(); }}><form className="admin-modal" onSubmit={onSubmit}>
    <div className="modal-head"><div><p>EVENT DETAILS</p><h2>{form.id ? "Edit event" : "Create an event"}</h2></div><button type="button" className="modal-close" onClick={onClose}>×</button></div>
    <label>Event name<input required value={form.name} onChange={(event) => update("name", event.target.value)} /></label>
    <label>Description<textarea rows="3" value={form.description || ""} onChange={(event) => update("description", event.target.value)} /></label>
    <label>Owner’s account email<input type="email" value={form.ownerEmail || ""} onChange={(event) => update("ownerEmail", event.target.value)} /><small>The owner needs an account first. They get the guest link by email when you publish, and can approve guest photos.</small></label>
    <label>Event date<input type="datetime-local" required value={form.eventDate || ""} onChange={(event) => update("eventDate", event.target.value)} /></label>
    <div className="form-two-col"><label>Content deadline<input type="datetime-local" value={form.contentDeadline || ""} onChange={(event) => update("contentDeadline", event.target.value)} /></label><label>Proof deadline<input type="datetime-local" value={form.proofDeadline || ""} onChange={(event) => update("proofDeadline", event.target.value)} /></label></div>
    <label>Guest keepsake discount (%)<input type="number" min="0" max="99.99" step="0.5" value={form.guestDiscountPercent ?? 0} onChange={(event) => update("guestDiscountPercent", event.target.value)} /><small>Applied automatically to guest orders started from this event page.</small></label>
    <label>Status<select value={form.status ?? "0"} onChange={(event) => update("status", event.target.value)}>{EVENT_STATUSES.map((status, index) => <option value={index} key={status}>{titleCase(status)}</option>)}</select></label>
    <div className="modal-actions"><button type="button" className="admin-secondary-button" onClick={onClose}>Cancel</button><button className="admin-primary-button">{form.id ? "Save changes" : "Create event"} <span>→</span></button></div>
  </form></div>;
}

function EventGuestToolsModal({ event, api, onClose }) {
  const [qr, setQr] = useState("");
  const [photos, setPhotos] = useState([]);
  const [error, setError] = useState("");
  const [busyPhoto, setBusyPhoto] = useState("");
  const guestUrl = `${window.location.origin}/event/${encodeURIComponent(event.guestCode)}`;

  const loadPhotos = useCallback(async () => {
    try {
      setPhotos(await api(`/api/v1/photos/events/${event.id}`));
      setError("");
    } catch (requestError) { setError(requestError.message); }
  }, [api, event.id]);

  useEffect(() => {
    QRCode.toDataURL(guestUrl, { width: 320, margin: 2, color: { dark: "#24362b", light: "#ffffff" } })
      .then(setQr)
      .catch((qrError) => setError(qrError.message));
    loadPhotos();
  }, [guestUrl, loadPhotos]);

  const moderate = async (photo, approved) => {
    setBusyPhoto(photo.id);
    try {
      await api(`/api/v1/photos/${photo.id}/approval?approved=${approved}`, { method: "POST" });
      await loadPhotos();
    } catch (requestError) { setError(requestError.message); }
    finally { setBusyPhoto(""); }
  };
  const pending = photos.filter((photo) => photo.status === 0);

  return <div className="modal-backdrop" onMouseDown={(e) => { if (e.target === e.currentTarget) onClose(); }}><section className="admin-modal event-guest-tools">
    <div className="modal-head"><div><p>EVENT GUEST EXPERIENCE</p><h2>{event.name}</h2></div><button type="button" className="modal-close" onClick={onClose}>×</button></div>
    <p>Scan or share this QR code to open the event guest page.</p>
    {qr && <div className="event-qr"><img src={qr} alt={`QR code for ${event.name} guest page`} /><a href={qr} download={`${event.guestCode}-guest-page.png`}>Download QR code</a><a href={guestUrl} target="_blank" rel="noreferrer">Open guest page ↗</a></div>}
    {Number(event.status) !== 1 && <div className="admin-alert error" role="status">This event is not published. Publish it in Edit event before guests can open the page.</div>}
    <div className="photo-review-heading"><div><p>PHOTO MODERATION</p><h3>{pending.length} awaiting review</h3></div><button className="row-action" onClick={loadPhotos}>Refresh</button></div>
    {error && <div className="admin-alert error" role="alert">{error}</div>}
    <div className="event-photo-review">{pending.map((photo) => <article key={photo.id}><img src={fileUrl(photo.fileUrl)} alt="Guest-submitted event" /><div><small>{photo.fileName}</small><div><button className="row-action" disabled={busyPhoto === photo.id} onClick={() => moderate(photo, true)}>Approve</button><button className="row-action danger" disabled={busyPhoto === photo.id} onClick={() => moderate(photo, false)}>Reject</button></div></div></article>)}{!pending.length && <p className="admin-footnote">No guest photos are waiting for review.</p>}</div>
  </section></div>;
}

function OrderDesign({ order, api, onChanged }) {
  const [designers, setDesigners] = useState([]);
  const [designerId, setDesignerId] = useState(order.designerId || "");
  const [proofs, setProofs] = useState(order.proofs || []);
  const [viewing, setViewing] = useState(false);
  const [message, setMessage] = useState({ error: false, text: "" });
  const [busy, setBusy] = useState(false);
  const latest = proofs[0];
  useEffect(() => { api("/api/v1/admin/designers").then(setDesigners).catch((requestError) => setMessage({ error: true, text: requestError.message })); }, [api]);
  const run = async (action, text) => {
    setBusy(true);
    try { await action(); setMessage({ error: false, text }); await onChanged(); }
    catch (requestError) { setMessage({ error: true, text: requestError.message }); }
    finally { setBusy(false); }
  };
  const assign = (id) => run(async () => {
    await api(`/api/v1/orders/${order.id}/designer`, { method: "PUT", body: JSON.stringify({ designerId: id || null }) });
    setDesignerId(id);
  }, id ? "Designer assigned and emailed." : "Designer removed.");
  const upload = (event) => {
    event.preventDefault();
    const form = event.currentTarget;
    run(async () => {
      await api(`/api/v1/proofs/orders/${order.id}`, { method: "POST", body: new FormData(form) });
      setProofs(await api(`/api/v1/proofs/orders/${order.id}`));
      form.reset();
    }, "Proof saved and the customer emailed.");
  };
  return <div className="order-design"><h3 className="detail-subhead">Design and proofs</h3>
    <label>Designer<select disabled={busy} value={designerId} onChange={(event) => assign(event.target.value)}><option value="">Not assigned</option>{designers.map((designer) => <option key={designer.id} value={designer.id}>{designer.fullName || designer.email}</option>)}</select></label>
    <p><a href={`/photo-studio/${order.id}`} target="_blank" rel="noreferrer">Open the customer’s photos ↗</a></p>
    {!designers.length && <p>Give someone the Designer role in Users to assign work.</p>}
    {latest && <><p><strong>Proof {latest.revisionNumber}: {{ Uploaded: "waiting for the customer", Approved: "approved", RevisionRequested: "changes requested" }[latest.status]}</strong>{latest.generalComment ? `\n${latest.generalComment}` : ""}</p>
      <button type="button" className="row-action" onClick={() => setViewing(!viewing)}>{viewing ? "Hide proof" : "View proof"}</button>{viewing && <ProofFile proof={latest} />}</>}
    {latest?.status !== "Approved" && <details><summary>Upload a proof yourself</summary><form onSubmit={upload}><label>PDF or image<input name="uploadFile" type="file" required accept="application/pdf,image/jpeg,image/png,image/webp" /></label><label>Note to the customer<textarea name="note" rows="2" maxLength="2000" /></label><button className="admin-secondary-button" disabled={busy}>Upload and email the customer</button></form></details>}
    {message.text && <div className={`admin-alert ${message.error ? "error" : "success"}`} role="status">{message.text}</div>}
  </div>;
}

function OrderModal({ order, api, onChanged, onClose, onStatus }) {
  return <div className="modal-backdrop" onMouseDown={(event) => { if (event.target === event.currentTarget) onClose(); }}><section className="admin-modal order-detail-modal">
    <div className="modal-head"><div><p>ORDER DETAIL</p><h2>{order.orderNumber}</h2></div><button type="button" className="modal-close" onClick={onClose}>×</button></div>
    <div className="order-detail-meta"><div><span>Customer</span><strong>{order.customerName || order.customerId}</strong><small>{[order.customerEmail, order.customerPhone].filter(Boolean).join(", ")}</small></div><div><span>Placed</span><strong>{date(order.createdAt)}</strong></div><div><span>Order total</span><strong>{money(order.totalAmount)}</strong></div></div>
    <div className="order-detail-status"><span>Update status</span><select className="admin-filter" value={order.status} onChange={(event) => onStatus(order, Number(event.target.value))}>{ORDER_STATUSES.map((status, index) => <option value={index} key={status}>{titleCase(status)}</option>)}</select></div>
    <OrderDesign order={order} api={api} onChanged={onChanged} />
    <h3 className="detail-subhead">Items</h3><div className="detail-items">{(order.items || []).map((item) => <div key={item.id}><span>{item.productName} <small>× {item.quantity}</small></span><strong>{money(item.lineTotal)}</strong></div>)}</div>
    <div className="order-totals"><div><span>Subtotal</span><strong>{money(order.subtotal)}</strong></div><div><span>Discount</span><strong>−{money(order.discountAmount)}</strong></div><div><span>50% deposit</span><strong>{money(order.depositAmount)}</strong></div><div><span>Balance</span><strong>{money(order.balanceAmount)}</strong></div></div>
    <h3 className="detail-subhead">Payment records</h3>
    {(order.payments || []).length ? <div className="detail-items">{order.payments.map((payment) => <div key={payment.id}><span>{payment.reference || "Payment"} · {titleCase(["Deposit", "Balance", "Guest Order"][payment.purpose] || payment.purpose)}</span><strong>{money(payment.amount)}</strong></div>)}</div> : <p className="modal-intro">No payment records yet.</p>}
    <div className="modal-actions"><button className="admin-primary-button" onClick={onClose}>Done</button></div>
  </section></div>;
}

export default AdminApp;

import { useCallback, useEffect, useMemo, useState } from "react";
import "./admin.css";
import MotionEffects from "./MotionEffects.jsx";

const API_BASE = (import.meta.env.VITE_API_BASE_URL || "https://localhost:7034").replace(/\/$/, "");
const NAV_ITEMS = [
  ["overview", "Overview", "◫"],
  ["orders", "Orders", "▤"],
  ["events", "Events", "✳"],
  ["users", "Users", "♙"],
  ["pricing", "Pricing", "◈"],
  ["reports", "Reports", "▥"],
  ["templates", "Site design", "✧"],
];
const LANDING_TEMPLATES = [
  { id: "editorial", name: "The Keepsake Edit", description: "An elegant editorial layout with layered photography and warm storytelling.", image: "https://images.unsplash.com/photo-1519741497674-611481863552?auto=format&fit=crop&w=700&q=75" },
  { id: "gallery", name: "The Celebration Gallery", description: "A cinematic, image-led experience made to put the celebration front and centre.", image: "https://images.unsplash.com/photo-1532712938310-34cb3982ef74?auto=format&fit=crop&w=700&q=75" },
  { id: "journal", name: "The Memory Journal", description: "A thoughtful magazine-inspired design with quiet details and a personal feel.", image: "https://images.unsplash.com/photo-1511285560929-80b456fea0bc?auto=format&fit=crop&w=700&q=75" },
];
const LANDING_THEMES = [
  { id: "light", name: "Soft light", description: "Warm paper, sage and understated clay." },
  { id: "dark", name: "After hours", description: "Deep charcoal, soft ivory and muted green." },
  { id: "terracotta", name: "Terracotta & teal", description: "Sun-warmed clay balanced with calm teal." },
];
const ORDER_STATUSES = ["PendingDeposit", "DepositPaid", "BalancePending", "Paid", "InProduction", "ReadyForPrint", "Completed", "Cancelled"];
const EVENT_STATUSES = ["Draft", "Published", "Completed", "Cancelled"];
const ROLES = ["Owner", "Guest", "Designer", "Admin", "SuperAdmin"];
const money = (value) => new Intl.NumberFormat("en-NG", { style: "currency", currency: "NGN", maximumFractionDigits: 0 }).format(value || 0);
const date = (value) => value ? new Date(value).toLocaleDateString("en-GB", { day: "2-digit", month: "short", year: "numeric" }) : "—";
const titleCase = (value) => String(value || "").replace(/([a-z])([A-Z])/g, "$1 $2");

async function request(path, { token, ...options } = {}) {
  const response = await fetch(`${API_BASE}${path}`, {
    ...options,
    headers: {
      ...(options.body ? { "Content-Type": "application/json" } : {}),
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
      ...options.headers,
    },
  });
  const raw = await response.text();
  let result;
  try { result = raw ? JSON.parse(raw) : null; } catch { result = raw; }
  if (!response.ok) {
    const message = typeof result === "string" ? result : result?.title || result?.message || result?.detail || (Array.isArray(result) ? result.join(", ") : `Request failed (${response.status})`);
    throw new Error(message);
  }
  return result;
}

function AdminApp() {
  const [session, setSession] = useState(() => {
    try { return JSON.parse(sessionStorage.getItem("keepsake-admin-session") || "null"); } catch { return null; }
  });
  const [login, setLogin] = useState({ email: "", password: "" });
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
  const [selectedOrder, setSelectedOrder] = useState(null);
  const [newRuleProduct, setNewRuleProduct] = useState(null);
  const [siteSettings, setSiteSettings] = useState({ template: "editorial", theme: "light" });
  const [savedSiteSettings, setSavedSiteSettings] = useState({ template: "editorial", theme: "light" });

  const isSuperAdmin = session?.roles?.includes("SuperAdmin") ?? false;
  const api = useCallback((path, options) => request(path, { ...options, token: session?.token }), [session?.token]);

  const loadSection = useCallback(async () => {
    if (!session?.token) return;
    setBusy(true);
    setError("");
    if (section === "pricing") setData(null);
    try {
      if (section === "overview") {
        const [dashboard, orders, notification] = await Promise.all([
          api("/api/v1/admin/dashboard"),
          api("/api/v1/admin/orders"),
          api("/api/v1/admin/notifications/status"),
        ]);
        setData({ dashboard, orders: orders.slice(0, 7), notification });
      } else if (section === "orders") {
        const params = new URLSearchParams();
        if (search.trim()) params.set("search", search.trim());
        if (statusFilter) params.set("status", statusFilter);
        setData(await api(`/api/v1/admin/orders?${params}`));
      } else if (section === "events") {
        const params = new URLSearchParams();
        if (search.trim()) params.set("search", search.trim());
        setData(await api(`/api/v1/admin/events?${params}`));
      } else if (section === "users") {
        const params = new URLSearchParams();
        if (search.trim()) params.set("search", search.trim());
        setData(await api(`/api/v1/admin/users?${params}`));
      } else if (section === "pricing") {
        const products = await api("/api/v1/admin/pricing");
        if (!Array.isArray(products)) throw new Error("The pricing service returned an unexpected response.");
        setData(products);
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
      if (section === "pricing") setData(null);
      setError(requestError.message);
    } finally {
      setBusy(false);
    }
  }, [api, range.from, range.to, search, section, session?.token, statusFilter]);

  useEffect(() => { loadSection(); }, [loadSection]);
  useEffect(() => {
    if (!notice) return undefined;
    const id = window.setTimeout(() => setNotice(""), 4500);
    return () => window.clearTimeout(id);
  }, [notice]);

  const doLogin = async (event) => {
    event.preventDefault();
    setBusy(true);
    setError("");
    try {
      const result = await request("/api/v1/auth/login", { method: "POST", body: JSON.stringify(login) });
      if (!result.roles?.some((role) => role === "Admin" || role === "SuperAdmin")) {
        throw new Error("This account does not have admin access. Ask a SuperAdmin to assign an Admin role.");
      }
      const next = { token: result.token, roles: result.roles, email: result.email };
      sessionStorage.setItem("keepsake-admin-session", JSON.stringify(next));
      setSession(next);
      setSection("overview");
    } catch (loginError) {
      setError(loginError.message);
    } finally {
      setBusy(false);
    }
  };

  const logout = () => {
    if (session?.token) {
      api("/api/v1/auth/logout", { method: "POST" }).catch(() => {
        setError("Signed out on this device. The server could not revoke the token; it remains valid until expiry.");
      });
    }
    sessionStorage.removeItem("keepsake-admin-session");
    setSession(null);
    setData(null);
    setSection("overview");
    setError("");
    setNotice("");
  };

  const changeOrderStatus = async (order, status) => {
    try {
      const result = await api(`/api/v1/orders/${order.id}/status`, { method: "POST", body: JSON.stringify({ status }) });
      setNotice(result.emailNotificationSent ? "Order updated and customer notification sent." : "Order updated. Email was not sent; check the SMTP configuration.");
      await loadSection();
      if (selectedOrder) setSelectedOrder({ ...selectedOrder, status });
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
      status: Number(form.status || 0),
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

  const saveProduct = async (product, form) => {
    try {
      await api(`/api/v1/admin/pricing/${product.id}`, { method: "PUT", body: JSON.stringify(form) });
      setNotice(`${form.name} saved.`);
      await loadSection();
    } catch (requestError) { setError(requestError.message); }
  };

  const saveRule = async (event) => {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const payload = {
      name: form.get("name"),
      parameter: form.get("parameter"),
      priceAdjustment: Number(form.get("priceAdjustment")),
      isActive: form.get("isActive") === "on",
    };
    try {
      await api(`/api/v1/admin/pricing/${newRuleProduct.id}/rules`, { method: "POST", body: JSON.stringify(payload) });
      setNewRuleProduct(null);
      setNotice("Pricing rule added.");
      await loadSection();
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
      setNotice("The live landing page design has been updated.");
    } catch (requestError) { setError(requestError.message); }
  };

  if (!session) {
    return (
      <div className="admin-login-shell" data-motion-root>
        <MotionEffects />
        <a className="admin-back-link" href="/">← Back to KeepSake</a>
        <form className="admin-login-card" onSubmit={doLogin}>
          <div className="admin-brand"><span>✳</span> keepsake<span>.</span></div>
          <p className="admin-eyebrow">STAFF ACCESS</p>
          <h1>Welcome <em>back.</em></h1>
          <p className="admin-login-copy">Sign in to manage orders, events and the details behind every keepsake.</p>
          {error && <div className="admin-alert error">{error}</div>}
          <label>Email address<input type="email" autoComplete="username" required value={login.email} onChange={(event) => setLogin({ ...login, email: event.target.value })} /></label>
          <label>Password<input type="password" autoComplete="current-password" required value={login.password} onChange={(event) => setLogin({ ...login, password: event.target.value })} /></label>
          <button className="admin-primary-button" disabled={busy}>{busy ? "Signing in…" : "Sign in to admin"} <span>→</span></button>
          <p className="admin-login-foot">Access is limited to Admin and SuperAdmin accounts.</p>
        </form>
      </div>
    );
  }

  return (
    <div className="admin-shell" data-motion-root>
      <MotionEffects />
      <aside className="admin-sidebar">
        <a className="admin-brand" href="/"><span>✳</span> keepsake<span>.</span></a>
        <div className="admin-sidebar-label">WORKSPACE</div>
        <nav className="admin-nav">
          {NAV_ITEMS.map(([id, label, icon]) => (
            <button key={id} className={section === id ? "active" : ""} onClick={() => { setSection(id); setSearch(""); setStatusFilter(""); }}>
              <span className="admin-nav-icon">{icon}</span>{label}
              {id === "orders" && data?.dashboard?.pendingOrders > 0 && <span className="nav-count">{data.dashboard.pendingOrders}</span>}
            </button>
          ))}
        </nav>
        <div className="admin-sidebar-bottom">
          <div className="admin-user-avatar">{session.email?.slice(0, 1).toUpperCase()}</div>
          <div className="admin-user-info"><strong>{session.email}</strong><span>{session.roles.includes("SuperAdmin") ? "Super admin" : "Administrator"}</span></div>
          <button className="logout-button" type="button" onClick={logout} title="Sign out" aria-label="Sign out">Sign out <span aria-hidden="true">↗</span></button>
        </div>
      </aside>

      <main className="admin-main">
        <header className="admin-topbar">
          <div className="admin-breadcrumb"><a href="/">KeepSake</a><span>/</span><strong>{NAV_ITEMS.find((item) => item[0] === section)?.[1]}</strong></div>
          <div className="admin-top-actions"><span className="admin-env-pill"><i /> Live workspace</span><a href="/" className="view-site-link">View site ↗</a></div>
        </header>
        <div className="admin-content">
          {(error || notice) && <div className={`admin-alert ${error ? "error" : "success"}`} role="status">{error || notice}<button onClick={() => { setError(""); setNotice(""); }}>×</button></div>}
          {busy && <div className="admin-loading"><span /> Loading workspace data…</div>}
          {section === "overview" && <Overview data={data} onOrders={() => setSection("orders")} onOrder={setSelectedOrder} />}
          {section === "orders" && <OrdersView data={data} search={search} setSearch={setSearch} statusFilter={statusFilter} setStatusFilter={setStatusFilter} onRefresh={loadSection} onStatus={changeOrderStatus} onOrder={setSelectedOrder} />}
          {section === "events" && <EventsView data={data} search={search} setSearch={setSearch} onCreate={() => setEventForm({ name: "", description: "", eventDate: "", contentDeadline: "", proofDeadline: "", status: "0" })} onEdit={(item) => setEventForm({ ...item, eventDate: localDateTime(item.eventDate), contentDeadline: localDateTime(item.contentDeadline), proofDeadline: localDateTime(item.proofDeadline), status: String(item.status) })} />}
          {section === "users" && <UsersView data={data} search={search} setSearch={setSearch} isSuperAdmin={isSuperAdmin} onRole={setUserRole} />}
          {section === "pricing" && <PricingView data={data} loading={busy} loadError={error} onSave={saveProduct} onAddRule={setNewRuleProduct} onRuleSave={async (product, rule) => {
            try {
              await api(`/api/v1/admin/pricing/${product.id}/rules/${rule.id}`, { method: "PUT", body: JSON.stringify(rule) });
              setNotice("Pricing rule updated.");
              await loadSection();
            } catch (requestError) { setError(requestError.message); }
          }} />}
          {section === "reports" && <ReportsView report={report} range={range} setRange={setRange} />}
          {section === "templates" && <SiteDesignView settings={siteSettings} setSettings={setSiteSettings} saved={savedSiteSettings} onSave={saveSiteSettings} />}
        </div>
      </main>

      {eventForm && <EventModal form={eventForm} setForm={setEventForm} onSubmit={saveEvent} onClose={() => setEventForm(null)} />}
      {newRuleProduct && <RuleModal product={newRuleProduct} onSubmit={saveRule} onClose={() => setNewRuleProduct(null)} />}
      {selectedOrder && <OrderModal order={selectedOrder} onClose={() => setSelectedOrder(null)} onStatus={changeOrderStatus} />}
    </div>
  );
}

function localDateTime(value) {
  if (!value) return "";
  const d = new Date(value);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}T${String(d.getHours()).padStart(2, "0")}:${String(d.getMinutes()).padStart(2, "0")}`;
}

function PageTitle({ eyebrow, title, description, action }) {
  return <div className="admin-page-title"><div><p>{eyebrow}</p><h1>{title}</h1>{description && <span>{description}</span>}</div>{action}</div>;
}

function Overview({ data, onOrders, onOrder }) {
  if (!data) return <PageTitle eyebrow="YOUR KEEP-SAKE STUDIO" title="Good afternoon." description="Your workspace is getting ready." />;
  const metrics = [
    ["Recorded revenue", money(data.dashboard.recordedRevenue), "Verified successful payment records"],
    ["All orders", data.dashboard.totalOrders, `${data.dashboard.pendingOrders} need attention`],
    ["Published events", data.dashboard.activeEvents, "Guest pages currently active"],
    ["Registered users", data.dashboard.totalUsers, `${data.dashboard.completedOrders} completed orders`],
  ];
  return <>
    <PageTitle eyebrow="YOUR KEEP-SAKE STUDIO" title="Good afternoon." description="A clear view of the moments and orders in motion." action={<button className="admin-primary-button compact" onClick={onOrders}>Review orders <span>→</span></button>} />
    <div className="admin-metric-grid">{metrics.map(([label, value, note]) => <article className="admin-metric" key={label}><span>{label}</span><strong>{value}</strong><small>{note}</small></article>)}</div>
    <div className="admin-overview-grid">
      <section className="admin-panel">
        <div className="panel-heading"><div><p>THE LATEST</p><h2>Recent orders</h2></div><button className="admin-link-button" onClick={onOrders}>All orders <span>→</span></button></div>
        <OrderTable orders={data.orders} onStatus={() => {}} onOrder={onOrder} compact />
      </section>
      <section className="admin-panel notification-panel">
        <div className="panel-heading"><div><p>DELIVERY CHECK</p><h2>Email notifications</h2></div><span className={`status-chip ${data.notification.configured ? "positive" : "warning"}`}>{data.notification.configured ? "Ready" : "Needs setup"}</span></div>
        <div className="notification-illustration">✉</div>
        <h3>{data.notification.configured ? "SMTP connection configured" : "Connect an email provider"}</h3>
        <p>{data.notification.message} Order confirmations and status updates are sent only when delivery is configured.</p>
        {!data.notification.configured && <div className="setup-hint"><strong>Configuration required</strong><span>SMTP host, port, account credentials and verified sender address.</span></div>}
      </section>
    </div>
    <div className="admin-footnote">Revenue shown is based on successful payment records in KeepSake. It is not Paystack settlement reconciliation.</div>
  </>;
}

function SiteDesignView({ settings, setSettings, saved, onSave }) {
  const isDirty = settings.template !== saved.template || settings.theme !== saved.theme;
  return <>
    <PageTitle eyebrow="YOUR PUBLIC FRONT DOOR" title="Site design" description="Choose the landing-page layout and colour palette visitors will see." action={<button className="admin-primary-button compact" onClick={onSave} disabled={!isDirty}>Publish design <span>↗</span></button>} />
    <section className="admin-panel template-settings-panel">
      <div className="panel-heading"><div><p>01 / CHOOSE A LAYOUT</p><h2>Landing page templates</h2></div><span className="status-chip positive">3 designs</span></div>
      <div className="template-choice-grid">{LANDING_TEMPLATES.map((template) => <button type="button" className={`template-choice ${settings.template === template.id ? "selected" : ""}`} key={template.id} onClick={() => setSettings({ ...settings, template: template.id })} aria-pressed={settings.template === template.id}>
        <span className={`template-preview template-preview-${template.id}`}><img src={template.image} alt="" /><i /><b>keepsake.</b><small>{template.name}</small></span>
        <span className="template-choice-copy"><strong>{template.name}</strong><small>{template.description}</small></span>
        <span className="template-radio" aria-hidden="true">{settings.template === template.id ? "✓" : ""}</span>
      </button>)}</div>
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

function OrderTable({ orders = [], onStatus, onOrder, compact = false }) {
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
    <p className="admin-footnote">Changing an order status may send an email notification if SMTP is configured. Payments shown are records only; Paystack verification is not connected.</p>
  </>;
}

function EventsView({ data, search, setSearch, onCreate, onEdit }) {
  return <>
    <PageTitle eyebrow="CELEBRATIONS IN MOTION" title="Events" description="Manage event details and the guest pages connected to orders." action={<button className="admin-primary-button compact" onClick={onCreate}>Add event <span>＋</span></button>} />
    <div className="admin-toolbar"><SearchBox value={search} onChange={setSearch} placeholder="Search event or guest code…" /><span className="results-count">{data?.length ?? 0} events</span></div>
    <section className="admin-panel table-panel"><div className="admin-table-wrap"><table className="admin-table"><thead><tr><th>EVENT</th><th>OWNER</th><th>EVENT DATE</th><th>ORDERS / PHOTOS</th><th>GUEST CODE</th><th>STATUS</th><th /></tr></thead><tbody>
      {(data || []).map((item) => <tr key={item.id}><td><strong>{item.name}</strong><small>{item.description || "No description"}</small></td><td><strong>{item.ownerName}</strong><small>{item.ownerEmail || item.ownerId}</small></td><td>{date(item.eventDate)}</td><td>{item.orderCount} orders <span className="muted-separator">/</span> {item.photoCount} photos</td><td><code>{item.guestCode}</code></td><td><StatusBadge value={EVENT_STATUSES[item.status] || item.status} /></td><td><button className="row-action" onClick={() => onEdit(item)}>Edit</button></td></tr>)}
    </tbody></table>{!data?.length && <div className="admin-empty"><strong>No events found</strong><p>Create an event to get started.</p></div>}</div></section>
    <p className="admin-footnote">Event setup is included here for staff administration. This does not introduce an owner-facing event dashboard.</p>
  </>;
}

function UsersView({ data, search, setSearch, isSuperAdmin, onRole }) {
  return <>
    <PageTitle eyebrow="PEOPLE & PERMISSIONS" title="Users" description="See who is on the platform and manage access deliberately." />
    <div className="admin-toolbar"><SearchBox value={search} onChange={setSearch} placeholder="Search name or email…" /><span className="results-count">{data?.length ?? 0} users</span></div>
    <section className="admin-panel table-panel"><div className="admin-table-wrap"><table className="admin-table"><thead><tr><th>PERSON</th><th>EMAIL</th><th>ROLE</th><th>ACCESS</th></tr></thead><tbody>
      {(data || []).map((user) => {
        const role = user.roles?.[0] || "Guest";
        const canManageRole = isSuperAdmin || !["Admin", "SuperAdmin"].includes(role);
        const roleOptions = isSuperAdmin ? ROLES : ["Owner", "Guest", "Designer"];
        return <tr key={user.id}><td><span className="person-cell"><span className="person-avatar">{user.fullName?.slice(0, 1)?.toUpperCase() || "?"}</span><strong>{user.fullName || "Unnamed user"}</strong></span></td><td>{user.email}</td><td>
          <select className="role-select" value={role} disabled={!canManageRole} onChange={(event) => onRole(user, event.target.value)}>{roleOptions.map((option) => <option key={option}>{option}</option>)}</select>
        </td><td><span className={`access-indicator ${canManageRole ? "active" : ""}`} />{canManageRole ? "Active" : "Protected role"}</td></tr>;
      })}
    </tbody></table>{!data?.length && <div className="admin-empty"><strong>No matching users</strong><p>Try a different search.</p></div>}</div></section>
    <p className="admin-footnote">{isSuperAdmin ? "SuperAdmins can assign elevated roles. Role changes take effect after the user signs in again for a refreshed token." : "Only a SuperAdmin can grant or change Admin and SuperAdmin access."} Password-reset emails require a configured email provider.</p>
  </>;
}

function PricingView({ data, loading, loadError, onSave, onAddRule, onRuleSave }) {
  return <>
    <PageTitle eyebrow="THE NUMBERS BEHIND THE STORY" title="Pricing" description="Keep product pricing and active adjustments in one place." />
    {loading && !data ? <div className="pricing-grid">{[1, 2, 3, 4].map((item) => <div className="product-editor-skeleton" key={item}><i /><i /><i /><i /></div>)}</div> :
      <div className="pricing-grid">{(Array.isArray(data) ? data : []).map((product) => <ProductEditor key={product.id} product={product} onSave={onSave} onAddRule={onAddRule} onRuleSave={onRuleSave} />)}</div>}
    {!loading && !data?.length && <section className="admin-panel admin-empty"><strong>{loadError ? "Pricing could not be loaded" : "No products configured"}</strong><p>{loadError ? "Check the API connection and try again." : "Products can be seeded or created through the API."}</p></section>}
    <p className="admin-footnote">Price changes apply to new orders and do not rewrite existing order totals. Price adjustments are currently additive rules.</p>
  </>;
}

function ProductEditor({ product, onSave, onAddRule, onRuleSave }) {
  const [form, setForm] = useState({ name: product.name, description: product.description || "", basePrice: product.basePrice, isActive: product.isActive });
  const [dirty, setDirty] = useState(false);
  const rules = Array.isArray(product.priceRules) ? product.priceRules : [];
  const activeAdjustments = rules.filter((rule) => rule.isActive).reduce((total, rule) => total + Number(rule.priceAdjustment || 0), 0);
  return <article className="admin-panel product-editor tilt-card" data-tilt>
    <div className="product-editor-head"><div><span className="product-type-label">{titleCase(["PreEventMagazine", "PostEventMagazine", "HardcoverPhotobook", "TravelBook"][product.type] || "Keepsake")}</span><h2>{product.name}</h2></div><span className={`status-chip ${product.isActive ? "positive" : "neutral"}`}>{product.isActive ? "Active" : "Paused"}</span></div>
    <label>Product name<input value={form.name} onChange={(event) => { setDirty(true); setForm({ ...form, name: event.target.value }); }} /></label>
    <label>Description<textarea rows="2" value={form.description} onChange={(event) => { setDirty(true); setForm({ ...form, description: event.target.value }); }} /></label>
    <div className="pricing-edit-row"><label>Base price (NGN)<input type="number" min="0" step="500" value={form.basePrice} onChange={(event) => { setDirty(true); setForm({ ...form, basePrice: Number(event.target.value) }); }} /></label><label className="toggle-label"><input type="checkbox" checked={form.isActive} onChange={(event) => { setDirty(true); setForm({ ...form, isActive: event.target.checked }); }} /> Available to order</label></div>
    <div className="price-preview"><span>Current configured unit price</span><strong>{money(Number(form.basePrice) + activeAdjustments)}</strong></div>
    <div className="rule-list-head"><strong>Price adjustments</strong><button className="admin-link-button" onClick={() => onAddRule(product)}>＋ Add rule</button></div>
    {rules.length ? <div className="rule-list">{rules.map((rule) => <label className="rule-row" key={rule.id}><span><strong>{rule.name}</strong><small>{rule.parameter}</small></span><strong>{rule.priceAdjustment >= 0 ? "+" : ""}{money(rule.priceAdjustment)}</strong><input aria-label={`Enable ${rule.name}`} type="checkbox" checked={rule.isActive} onChange={(event) => onRuleSave(product, { name: rule.name, parameter: rule.parameter, priceAdjustment: rule.priceAdjustment, isActive: event.target.checked, id: rule.id })} /></label>)}</div> : <p className="no-rules">No price adjustments configured.</p>}
    {dirty && <button className="admin-primary-button save-product" onClick={() => { onSave(product, form); setDirty(false); }}>Save product <span>✓</span></button>}
  </article>;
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
    <label>Event date<input type="datetime-local" required value={form.eventDate || ""} onChange={(event) => update("eventDate", event.target.value)} /></label>
    <div className="form-two-col"><label>Content deadline<input type="datetime-local" value={form.contentDeadline || ""} onChange={(event) => update("contentDeadline", event.target.value)} /></label><label>Proof deadline<input type="datetime-local" value={form.proofDeadline || ""} onChange={(event) => update("proofDeadline", event.target.value)} /></label></div>
    <label>Status<select value={form.status ?? "0"} onChange={(event) => update("status", event.target.value)}>{EVENT_STATUSES.map((status, index) => <option value={index} key={status}>{titleCase(status)}</option>)}</select></label>
    <div className="modal-actions"><button type="button" className="admin-secondary-button" onClick={onClose}>Cancel</button><button className="admin-primary-button">{form.id ? "Save changes" : "Create event"} <span>→</span></button></div>
  </form></div>;
}

function RuleModal({ product, onSubmit, onClose }) {
  return <div className="modal-backdrop" onMouseDown={(event) => { if (event.target === event.currentTarget) onClose(); }}><form className="admin-modal" onSubmit={onSubmit}>
    <div className="modal-head"><div><p>PRICE ADJUSTMENT</p><h2>Add a pricing rule</h2></div><button type="button" className="modal-close" onClick={onClose}>×</button></div>
    <p className="modal-intro">This rule adjusts the unit price for <strong>{product.name}</strong>. Adjustments are currently added to the base price.</p>
    <label>Rule name<input name="name" required placeholder="e.g. Premium linen cover" /></label>
    <label>Parameter<input name="parameter" required placeholder="e.g. cover=linen" /></label>
    <label>Price adjustment (NGN)<input name="priceAdjustment" type="number" step="100" required defaultValue="0" /></label>
    <label className="toggle-label"><input name="isActive" type="checkbox" defaultChecked /> Rule is active</label>
    <div className="modal-actions"><button type="button" className="admin-secondary-button" onClick={onClose}>Cancel</button><button className="admin-primary-button">Add rule <span>→</span></button></div>
  </form></div>;
}

function OrderModal({ order, onClose, onStatus }) {
  return <div className="modal-backdrop" onMouseDown={(event) => { if (event.target === event.currentTarget) onClose(); }}><section className="admin-modal order-detail-modal">
    <div className="modal-head"><div><p>ORDER DETAIL</p><h2>{order.orderNumber}</h2></div><button type="button" className="modal-close" onClick={onClose}>×</button></div>
    <div className="order-detail-meta"><div><span>Customer</span><strong>{order.customerName || order.customerId}</strong><small>{order.customerEmail || ""}</small></div><div><span>Placed</span><strong>{date(order.createdAt)}</strong></div><div><span>Order total</span><strong>{money(order.totalAmount)}</strong></div></div>
    <div className="order-detail-status"><span>Update status</span><select className="admin-filter" value={order.status} onChange={(event) => onStatus(order, Number(event.target.value))}>{ORDER_STATUSES.map((status, index) => <option value={index} key={status}>{titleCase(status)}</option>)}</select></div>
    <h3 className="detail-subhead">Items</h3><div className="detail-items">{(order.items || []).map((item) => <div key={item.id}><span>{item.productName} <small>× {item.quantity}</small></span><strong>{money(item.lineTotal)}</strong></div>)}</div>
    <div className="order-totals"><div><span>Subtotal</span><strong>{money(order.subtotal)}</strong></div><div><span>Discount</span><strong>−{money(order.discountAmount)}</strong></div><div><span>50% deposit</span><strong>{money(order.depositAmount)}</strong></div><div><span>Balance</span><strong>{money(order.balanceAmount)}</strong></div></div>
    <h3 className="detail-subhead">Payment records <small>(not independently verified)</small></h3>
    {(order.payments || []).length ? <div className="detail-items">{order.payments.map((payment) => <div key={payment.id}><span>{payment.reference || "Payment"} · {titleCase(["Deposit", "Balance", "Guest Order"][payment.purpose] || payment.purpose)}</span><strong>{money(payment.amount)}</strong></div>)}</div> : <p className="modal-intro">No payment records yet.</p>}
    <div className="modal-actions"><button className="admin-primary-button" onClick={onClose}>Done</button></div>
  </section></div>;
}

export default AdminApp;

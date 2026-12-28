import { useState } from "react";
import { PageTitle, money } from "./AdminShared.jsx";
import { fileUrl } from "./session.js";

// The base type decides how an order is made: only Travel Books open the page editor.
const BASE_TYPES = [
  [4, "Another kind of keepsake", "Cards, calendars, albums, prints or anything else you make for events and travel."],
  [0, "Pre-event magazine", "Another version of the magazine made before the event."],
  [1, "Post-event magazine", "Another version of the magazine made after the event."],
  [2, "Hardcover photobook", "Another version of the hardcover event photobook."],
  [3, "Travel Book", "Customers design this one themselves in the page editor."],
];
const typeName = (product) => product.kindName || BASE_TYPES.find(([type]) => type === product.type)?.[1] || "Keepsake";
const emptyOption = () => ({ id: crypto.randomUUID(), key: null, name: "", pageCount: "", regularPrice: "", launchPrice: "" });
const priceLabel = (product) => {
  const prices = product.priceOptions.map((option) => option.regularPrice);
  if (!prices.length) return "No price yet";
  const [lowest, highest] = [Math.min(...prices), Math.max(...prices)];
  return lowest === highest ? money(lowest) : `${money(lowest)} to ${money(highest)}`;
};
const toForm = (product) => ({
  id: product?.id || null,
  type: product?.type ?? 4,
  kindName: product?.kindName || "",
  name: product?.name || "",
  description: product?.description || "",
  specification: product?.specification || "",
  isActive: product?.isActive ?? true,
  minimumQuantity: product?.minimumQuantity ?? 1,
  maximumQuantity: product?.maximumQuantity ?? 100,
  imageUrl: product?.imageUrl || "",
  options: product ? product.priceOptions.map((option) => ({ ...option, id: option.key, pageCount: option.pageCount ?? "", launchPrice: option.launchPrice ?? "" })) : [emptyOption()],
});
const numberOrNull = (value) => value === "" || value === null ? null : Number(value);

export default function ProductsView({ data, loading, loadError, api, onSaved, settings, setSettings, saved, onSaveSettings }) {
  const [editing, setEditing] = useState(null);
  const settingsChanged = settings.launchStartDate !== saved.launchStartDate || settings.launchEndDate !== saved.launchEndDate ||
    Number(settings.defaultGuestDiscountPercent) !== Number(saved.defaultGuestDiscountPercent);
  const products = Array.isArray(data) ? data : [];
  return <>
    <PageTitle eyebrow="WHAT CUSTOMERS CAN ORDER" title="Products and prices" description="Add new kinds of keepsake, change prices and choose what is on sale." action={<button className="admin-primary-button compact" onClick={() => setEditing(toForm(null))}>Add product <span>＋</span></button>} />
    {loading && !data ? <div className="pricing-grid">{[1, 2, 3, 4].map((item) => <div className="product-editor-skeleton" key={item}><i /><i /><i /><i /></div>)}</div> :
      <div className="product-list">{products.map((product) => <article className="admin-panel product-row" key={product.id}>
        {product.imageUrl ? <img src={fileUrl(product.imageUrl)} alt="" /> : <div className="product-row-placeholder" aria-hidden="true">◈</div>}
        <div><span className="product-type-label">{typeName(product)}</span><h2>{product.name}</h2><p>{product.priceOptions.map((option) => option.name).join(", ") || "Add a price option to open checkout."}</p></div>
        <div className="product-row-price"><strong>{priceLabel(product)}</strong><small>{product.minimumQuantity === product.maximumQuantity ? `Exactly ${product.minimumQuantity} per order` : `${product.minimumQuantity} to ${product.maximumQuantity} per order`}</small></div>
        <span className={`status-chip ${!product.isActive ? "neutral" : product.priceOptions.length ? "positive" : "warning"}`}>{!product.isActive ? "Hidden" : product.priceOptions.length ? "On sale" : "Price to be confirmed"}</span>
        <button className="row-action" onClick={() => setEditing(toForm(product))}>Edit</button>
      </article>)}</div>}
    {!loading && !products.length && <section className="admin-panel admin-empty"><strong>{loadError ? "Products could not be loaded" : "No products yet"}</strong><p>{loadError ? "Check the API connection and try again." : "Add your first product to open the shop."}</p></section>}
    <section className="admin-panel launch-settings-panel">
      <div className="panel-heading"><div><p>LAUNCH OFFER AND GUEST DISCOUNT</p><h2>One month from go-live</h2></div>{settingsChanged && <button className="admin-primary-button compact" onClick={onSaveSettings}>Save schedule</button>}</div>
      <p>Launch prices apply only between these dates. Leave both blank until the go-live date is known.</p>
      <div className="pricing-edit-row">
        <label>Launch start date<input type="date" value={settings.launchStartDate || ""} onChange={(event) => setSettings({ ...settings, launchStartDate: event.target.value })} /></label>
        <label>Launch end date<input type="date" value={settings.launchEndDate || ""} onChange={(event) => setSettings({ ...settings, launchEndDate: event.target.value })} /></label>
        <label>Default event guest discount (%)<input type="number" min="0" max="99.99" step="0.5" value={settings.defaultGuestDiscountPercent ?? 10} onChange={(event) => setSettings({ ...settings, defaultGuestDiscountPercent: Number(event.target.value) })} /></label>
      </div>
      <small>New events start with this guest discount. Each event can still be edited separately.</small>
    </section>
    <p className="admin-footnote">Prices include VAT. Price changes apply to new orders only. Delivery is a separate cost.</p>
    {editing && <ProductModal initial={editing} api={api} onClose={() => setEditing(null)} onSaved={async (name) => { setEditing(null); await onSaved(name); }} />}
  </>;
}

function ProductModal({ initial, api, onClose, onSaved }) {
  const [form, setForm] = useState(initial);
  const [file, setFile] = useState(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const isNew = !initial.id;
  const isNewKind = form.type === 4;
  const update = (key, value) => setForm((current) => ({ ...current, [key]: value }));
  const updateOption = (id, key, value) => setForm((current) => ({ ...current, options: current.options.map((option) => option.id === id ? { ...option, [key]: value } : option) }));
  const submit = async (event) => {
    event.preventDefault();
    setBusy(true);
    setError("");
    try {
      const product = await api(form.id ? `/api/v1/admin/products/${form.id}` : "/api/v1/admin/products", {
        method: form.id ? "PUT" : "POST",
        body: JSON.stringify({
          type: form.type, name: form.name, kindName: form.kindName || null, description: form.description || null, specification: form.specification || null,
          isActive: form.isActive, minimumQuantity: Number(form.minimumQuantity), maximumQuantity: Number(form.maximumQuantity),
          options: form.options.map((option) => ({ key: option.key, name: option.name, pageCount: numberOrNull(option.pageCount), regularPrice: Number(option.regularPrice), launchPrice: numberOrNull(option.launchPrice) })),
        }),
      });
      if (file) {
        // If only the picture fails, a second save must update this product instead of adding it again.
        setForm(toForm(product));
        const body = new FormData();
        body.append("uploadFile", file);
        await api(`/api/v1/admin/products/${product.id}/image`, { method: "POST", body });
      }
      await onSaved(product.name);
    } catch (requestError) { setError(requestError.message); setBusy(false); }
  };
  return <div className="modal-backdrop"><form className="admin-modal product-modal" onSubmit={submit}>
    <div className="modal-head"><div><p>{isNew ? "NEW PRODUCT" : "EDIT PRODUCT"}</p><h2>{form.name || "Add a product"}</h2></div><button type="button" className="modal-close" aria-label="Close" onClick={onClose}>×</button></div>
    {isNew && <label>What are you adding?<select value={form.type} onChange={(event) => update("type", Number(event.target.value))}>{BASE_TYPES.map(([type, name]) => <option key={type} value={type}>{name}</option>)}</select><small>{BASE_TYPES.find(([type]) => type === form.type)[2]}</small></label>}
    <div className="form-two-col">
      <label>Kind of keepsake{!isNewKind && " (optional)"}<input required={isNewKind} maxLength="80" value={form.kindName} onChange={(event) => update("kindName", event.target.value)} placeholder="e.g. Event calendar" /></label>
      <label>Product name<input required maxLength="120" value={form.name} onChange={(event) => update("name", event.target.value)} placeholder="e.g. Our Year Calendar" /></label>
    </div>
    <label>Description<textarea rows="3" maxLength="2000" value={form.description} onChange={(event) => update("description", event.target.value)} /></label>
    <label>Specification<input maxLength="300" value={form.specification} onChange={(event) => update("specification", event.target.value)} placeholder="e.g. A4, wire bound, 250 gsm" /></label>
    <label>Picture<input type="file" accept="image/jpeg,image/png,image/webp" onChange={(event) => setFile(event.target.files?.[0] || null)} /><small>{form.imageUrl ? "Choosing a file replaces the current picture. " : ""}JPEG, PNG or WebP, up to 8 MB.</small></label>
    <div className="form-two-col">
      <label>Fewest per order<input type="number" required min="1" max="10000" value={form.minimumQuantity} onChange={(event) => update("minimumQuantity", event.target.value)} /></label>
      <label>Most per order<input type="number" required min={form.minimumQuantity || 1} max="10000" value={form.maximumQuantity} onChange={(event) => update("maximumQuantity", event.target.value)} /></label>
    </div>
    <h3 className="detail-subhead">Options and prices</h3>
    <p className="modal-intro">Each option is one choice at checkout, such as a page count or a size. Prices are per copy in naira, VAT included. {form.type === 3 ? "Travel Books need a page count from 8 to 48, in multiples of four." : "With no options, the shop shows “Price to be confirmed”."}</p>
    {form.options.map((option, index) => <fieldset className="option-row" key={option.id}><legend>Option {index + 1}</legend>
      <label>Name<input required maxLength="100" value={option.name} onChange={(event) => updateOption(option.id, "name", event.target.value)} placeholder="e.g. 24 pages" /></label>
      <label>Pages<input type="number" min="1" max="1000" required={form.type === 3} value={option.pageCount} onChange={(event) => updateOption(option.id, "pageCount", event.target.value)} placeholder="None" /></label>
      <label>Price (₦)<input type="number" required min="0.01" step="0.01" value={option.regularPrice} onChange={(event) => updateOption(option.id, "regularPrice", event.target.value)} /></label>
      <label>Launch price (₦)<input type="number" min="0.01" step="0.01" value={option.launchPrice} onChange={(event) => updateOption(option.id, "launchPrice", event.target.value)} placeholder="None" /></label>
      <button type="button" className="row-action" aria-label={`Remove option ${index + 1}`} onClick={() => update("options", form.options.filter((item) => item.id !== option.id))}>Remove</button>
    </fieldset>)}
    <button type="button" className="admin-secondary-button" onClick={() => update("options", [...form.options, emptyOption()])}>Add option</button>
    <label className="toggle-label"><input type="checkbox" checked={form.isActive} onChange={(event) => update("isActive", event.target.checked)} /> Show this product in the shop</label>
    {error && <div className="admin-alert error" role="alert">{error}</div>}
    <div className="modal-actions"><button type="button" className="admin-secondary-button" onClick={onClose}>Cancel</button><button className="admin-primary-button" disabled={busy}>{busy ? "Saving…" : isNew ? "Add product" : "Save product"}</button></div>
  </form></div>;
}

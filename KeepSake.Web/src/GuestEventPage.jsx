import { useEffect, useMemo, useState } from "react";
import { apiRequest as request, fileUrl } from "./session.js";
import "./guest-event.css";

const CART_KEY = "keepsake-shopping-cart";
const MAX_PHOTOS = 30;
const MAX_BYTES = 20 * 1024 * 1024;
const images = [
  "https://images.unsplash.com/photo-1511285560929-80b456fea0bc?auto=format&fit=crop&w=900&q=82",
  "https://images.unsplash.com/photo-1464366400600-7168b8af9bc3?auto=format&fit=crop&w=900&q=82",
  "https://images.unsplash.com/photo-1519741497674-611481863552?auto=format&fit=crop&w=900&q=82",
  "https://images.unsplash.com/photo-1532712938310-34cb3982ef74?auto=format&fit=crop&w=900&q=82",
];
const money = (value) => new Intl.NumberFormat("en-NG", { style: "currency", currency: "NGN", maximumFractionDigits: 0 }).format(value || 0);

function readCart() {
  try {
    const stored = JSON.parse(localStorage.getItem(CART_KEY) || "[]");
    return Array.isArray(stored) ? stored : [];
  } catch { return []; }
}

export default function GuestEventPage() {
  const guestCode = decodeURIComponent(window.location.pathname.slice("/event/".length));
  const [event, setEvent] = useState(null);
  const [files, setFiles] = useState([]);
  const [progress, setProgress] = useState("");
  const [quantities, setQuantities] = useState({});
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");
  const [basketError, setBasketError] = useState("");

  useEffect(() => {
    let active = true;
    request(`/api/v1/events/guest/${encodeURIComponent(guestCode)}`)
      .then((guestEvent) => { if (active) setEvent(guestEvent); })
      .catch((requestError) => { if (active) setError(requestError.message); });
    return () => { active = false; };
  }, [guestCode]);

  const eventDate = useMemo(() => event?.eventDate ? new Date(event.eventDate).toLocaleDateString("en-GB", { dateStyle: "long" }) : "", [event?.eventDate]);
  const addToBasket = (copy, quantity) => {
    const cart = readCart();
    if (cart.some((item) => item.eventId !== event.id)) {
      setBasketError("Your basket has items from the shop or another event. Empty it before you add copies from this event.");
      return;
    }
    const maximum = copy.maximumQuantity || 100;
    if (cart.filter((item) => item.product.id === copy.productId).reduce((total, item) => total + item.quantity, 0) + quantity > maximum) {
      setBasketError(`You can order up to ${maximum} copies of the ${copy.name}.`);
      return;
    }
    setBasketError("");
    const key = `${copy.sourceItemId}:${event.id}`;
    const existing = cart.find((item) => item.key === key);
    const next = existing
      ? cart.map((item) => item.key === key ? { ...item, quantity: item.quantity + quantity } : item)
      : [...cart, {
        key,
        product: { id: copy.productId, name: copy.name, type: copy.type, imageUrl: copy.imageUrl, minimumQuantity: copy.minimumQuantity, maximumQuantity: copy.maximumQuantity, priceOptions: [copy.option] },
        quantity,
        sourceItemId: copy.sourceItemId,
        priceOptionKey: copy.option.key,
        pageCount: copy.option.pageCount,
        eventId: event.id,
        eventCode: event.guestCode,
        eventName: event.name,
        guestDiscountPercent: event.guestDiscountPercent,
      }];
    localStorage.setItem(CART_KEY, JSON.stringify(next));
    window.location.assign("/cart");
  };

  const chooseFiles = (list) => {
    const chosen = [...list].slice(0, MAX_PHOTOS);
    const large = chosen.filter((item) => item.size > MAX_BYTES);
    setNotice("");
    setError([list.length > MAX_PHOTOS && `You can send ${MAX_PHOTOS} photos at a time. We kept the first ${MAX_PHOTOS}.`,
      large.length && `Too large, so left out: ${large.map((item) => item.name).join(", ")}. A photo can be up to 20 MB.`].filter(Boolean).join(" "));
    setFiles(chosen.filter((item) => item.size <= MAX_BYTES));
  };
  const submitPhotos = async (e) => {
    e.preventDefault();
    const form = e.currentTarget;
    const failed = [];
    const reasons = new Set();
    setBusy(true);
    setError("");
    setNotice("");
    for (const [index, file] of files.entries()) {
      setProgress(`Sending photo ${index + 1} of ${files.length}…`);
      const body = new FormData();
      body.append("uploadFile", file);
      try { await request(`/api/v1/photos/guest/${encodeURIComponent(guestCode)}`, { method: "POST", body }); }
      catch (requestError) { failed.push(file); reasons.add(requestError.message); }
    }
    const sent = files.length - failed.length;
    // Photos that did not go through stay chosen, so one press tries them again.
    setFiles(failed);
    if (!failed.length) form.reset();
    if (failed.length) setError(`${failed.length} ${failed.length === 1 ? "photo was" : "photos were"} not sent: ${[...reasons].join(" ")} Press the button to try again.`);
    if (sent) setNotice(`Thank you! ${sent === 1 ? "Your photo was" : `Your ${sent} photos were`} sent. ${sent === 1 ? "It appears" : "They appear"} in the gallery once the host has approved ${sent === 1 ? "it" : "them"}.`);
    setBusy(false);
    setProgress("");
  };

  if (error && !event) return <main className="guest-event-shell"><a className="guest-brand" href="/" aria-label="DearMemory home"><img src="/brand/dearmemory-logo-primary.svg" alt="DearMemory" /></a><section className="guest-event-message"><p>EVENT PAGE</p><h1>This guest page isn’t available.</h1><span>{error}</span><a href="/">Return to DearMemory</a></section></main>;
  if (!event) return <main className="guest-event-shell"><div className="guest-event-message">Opening your event page…</div></main>;

  const discount = Number(event.guestDiscountPercent || 0);
  return <main className="guest-event-shell">
    <header className="guest-header"><a className="guest-brand" href="/" aria-label="DearMemory home"><img src="/brand/dearmemory-logo-primary.svg" alt="DearMemory" /></a><a href="/track">Find my order</a></header>
    <section className="guest-hero">
      <div className="guest-hero-image"><img src={images[2]} alt="" /><span>THE DAY WE’RE KEEPING</span></div>
      <div className="guest-hero-copy"><p className="guest-kicker">A LITTLE PAGE FOR A BIG DAY</p><h1>{event.name}</h1>{eventDate && <p className="guest-date">{eventDate}</p>}<p>{event.description || "A place for everyone to share the photographs and moments that made this celebration special."}</p>
        {discount > 0 && <div className="guest-discount"><strong>{discount}% off</strong><span>copies of this celebration’s keepsakes</span></div>}
        <div className="guest-actions"><a className="guest-button" href="#share-photos">Share your photos</a><a className="guest-button is-quiet" href="#guest-keepsakes">Order a copy</a></div>
      </div>
    </section>
    <section className="guest-share" id="share-photos">
      <div><p className="guest-kicker">YOU WERE THERE, TOO</p><h2>Share your<br /><em>photos.</em></h2><p>Choose your favourite photos from the celebration and send them all at once. The host approves them before they appear in the gallery.</p></div>
      <form className="guest-upload-form" onSubmit={submitPhotos}>
        <label className="guest-dropzone"><span className="guest-upload-icon">＋</span><strong>{files.length ? `${files.length} ${files.length === 1 ? "photo" : "photos"} chosen` : "Choose photos"}</strong><small>Up to {MAX_PHOTOS} at a time. JPEG, PNG or WebP, 20 MB each.</small><input type="file" multiple accept="image/jpeg,image/png,image/webp" aria-label="Choose photos" disabled={busy} onChange={(e) => chooseFiles(e.target.files || [])} /></label>
        <label className="guest-photo-consent"><input type="checkbox" required /><span>I may share these photos, and I know the host reviews them first.</span></label>
        {error && <p className="guest-error" role="alert">{error}</p>}{notice && <p className="guest-notice" role="status">{notice}</p>}
        <button className="guest-button" disabled={busy || !files.length}>{busy ? progress : files.length > 1 ? `Send ${files.length} photos` : "Send photo"}</button>
      </form>
    </section>
    <section className="guest-gallery-section">
      <div className="guest-section-heading"><div><p className="guest-kicker">EVERY ANGLE, EVERY LITTLE MOMENT</p><h2>The celebration <em>gallery.</em></h2></div><span>{event.photos.length} shared {event.photos.length === 1 ? "photo" : "photos"}</span></div>
      {event.photos.length ? <div className="guest-photo-grid">{event.photos.map((photo) => <figure key={photo.id}><img src={fileUrl(photo.fileUrl)} alt="A guest memory from this event" loading="lazy" /></figure>)}</div> :
        <div className="guest-gallery-empty"><span>✳</span><p>The gallery is waiting for its first approved photo.</p></div>}
    </section>
    <section className="guest-products" id="guest-keepsakes"><div className="guest-section-heading"><div><p className="guest-kicker">A MEMORY TO TAKE HOME</p><h2>Order a <em>copy.</em></h2></div>{discount > 0 && event.copies.length > 0 && <span>Your {discount}% guest discount is already in the prices</span>}</div>
      {basketError && <p className="guest-error" role="alert">{basketError} <a href="/cart">Review your basket</a></p>}
      {event.copies.length ? <div className="guest-product-grid">{event.copies.map((copy) => {
        const minimum = copy.minimumQuantity || 1;
        const maximum = copy.maximumQuantity || 100;
        const quantity = quantities[copy.sourceItemId] ?? minimum;
        const clamp = (value) => Math.max(minimum, Math.min(maximum, Math.round(Number(value)) || minimum));
        const choose = (value) => setQuantities((current) => ({ ...current, [copy.sourceItemId]: value }));
        const price = Number(copy.option.currentPrice);
        const guestPrice = price * (100 - discount) / 100;
        return <article className="guest-product-card" key={copy.sourceItemId}><img src={copy.imageUrl ? fileUrl(copy.imageUrl) : images[Math.max(0, copy.type) % images.length]} alt="" loading="lazy" /><div><p>A copy of the keepsake made for {event.name}, exactly as the host approved it.</p><h3>{copy.name}</h3>
          <p className="guest-pricing-note">{[copy.option.name, copy.specification].filter(Boolean).join(". ")}</p>
          <div className="guest-product-price">{discount > 0 && <del>{money(price)}</del>}<strong>{money(guestPrice)} per copy</strong></div>
          <label className="guest-quantity">Copies<input type="number" min={minimum} max={maximum} disabled={minimum === maximum} value={quantity} onChange={(e) => choose(e.target.value)} onBlur={() => choose(clamp(quantity))} /></label>
          <p className="guest-pricing-note">{minimum > 1 ? `At least ${minimum} copies. ` : ""}{clamp(quantity)} {clamp(quantity) === 1 ? "copy" : "copies"}: <strong>{money(guestPrice * clamp(quantity))}</strong>, VAT included. Delivery is added to the balance.</p>
          <button className="guest-button" type="button" onClick={() => addToBasket(copy, clamp(quantity))}>Add to basket</button></div></article>;
      })}</div> : <div className="guest-gallery-empty"><span>✳</span><p>Copies are not open yet. You can order one here as soon as the host has approved the finished design. Come back with the same link or QR code.</p></div>}
    </section>
    <footer className="guest-footer"><a className="guest-brand" href="/" aria-label="DearMemory home"><img src="/brand/dearmemory-monogram-primary.svg" alt="DearMemory" /></a><span>For all the days you want to keep.</span><a href="/help">Help</a></footer>
  </main>;
}

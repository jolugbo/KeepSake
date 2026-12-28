import { lazy, Suspense, useEffect, useRef, useState } from "react";
import AdminApp from "./AdminApp.jsx";
import { GalleryTemplate, JournalTemplate } from "./LandingTemplates.jsx";
import MotionEffects from "./MotionEffects.jsx";
import Storefront from "./Storefront.jsx";
import GuestEventPage from "./GuestEventPage.jsx";
import AccountPage from "./AccountPage.jsx";
import PhotographerPage from "./PhotographerPage.jsx";
import DesignerPage from "./DesignerPage.jsx";
import { ForgotPasswordPage, LoginPage, RegisterPage, ResetPasswordPage, VerifyEmailPage } from "./AuthPages.jsx";
import { API_BASE, getSession, homeFor } from "./session.js";
const PhotoStudio = lazy(() => import("./PhotoStudio.jsx"));
const TravelBookEditor = lazy(() => import("./TravelBookEditor.jsx"));

const photos = "https://images.unsplash.com/photo-1519741497674-611481863552?auto=format&fit=crop&w=1400&q=88";
const couple = "https://images.unsplash.com/photo-1511285560929-80b456fea0bc?auto=format&fit=crop&w=850&q=86";
const details = "https://images.unsplash.com/photo-1464366400600-7168b8af9bc3?auto=format&fit=crop&w=850&q=86";
const celebration = "https://images.unsplash.com/photo-1532712938310-34cb3982ef74?auto=format&fit=crop&w=1100&q=86";

function Icon({ name, size = 20 }) {
  const common = { width: size, height: size, viewBox: "0 0 24 24", fill: "none", stroke: "currentColor", strokeWidth: 1.65, strokeLinecap: "round", strokeLinejoin: "round", "aria-hidden": true };
  const paths = {
    arrow: <><path d="M4.75 12h14.5" /><path d="m13 5.75 6.25 6.25L13 18.25" /></>,
    book: <><path d="M4 5.5A2.5 2.5 0 0 1 6.5 3H20v17H6.5A2.5 2.5 0 0 1 4 17.5z" /><path d="M4 16.5A2.5 2.5 0 0 1 6.5 14H20" /><path d="M8 7h7" /></>,
    heart: <path d="M20.8 8.8c0 5.2-8.8 10-8.8 10s-8.8-4.8-8.8-10a4.7 4.7 0 0 1 8.8-2.2 4.7 4.7 0 0 1 8.8 2.2Z" />,
    camera: <><path d="M4 7.5h3l1.5-2h7l1.5 2h3A1.5 1.5 0 0 1 21.5 9v9a1.5 1.5 0 0 1-1.5 1.5H4A1.5 1.5 0 0 1 2.5 18V9A1.5 1.5 0 0 1 4 7.5Z" /><circle cx="12" cy="13" r="3.25" /></>,
    sparkles: <><path d="m12 3 1.4 5.6L19 10l-5.6 1.4L12 17l-1.4-5.6L5 10l5.6-1.4z" /><path d="m19 16 .7 2.3L22 19l-2.3.7L19 22l-.7-2.3L16 19l2.3-.7z" /><path d="m5 2 .55 1.45L7 4l-1.45.55L5 6l-.55-1.45L3 4l1.45-.55z" /></>,
    menu: <><path d="M4 7h16" /><path d="M4 12h16" /><path d="M4 17h16" /></>,
    check: <path d="m5 12.5 4.2 4.2L19 7" />,
  };
  return <svg {...common}>{paths[name]}</svg>;
}

function Counter({ value }) {
  const [shown, setShown] = useState(null);
  const [hasEntered, setHasEntered] = useState(false);
  const counterRef = useRef(null);
  const previous = useRef(0);

  useEffect(() => {
    const element = counterRef.current;
    if (!element || !("IntersectionObserver" in window)) {
      setHasEntered(true);
      return undefined;
    }
    const observer = new IntersectionObserver(([entry]) => {
      if (entry.isIntersecting) {
        setHasEntered(true);
        observer.disconnect();
      }
    }, { threshold: 0.3 });
    observer.observe(element);
    return () => observer.disconnect();
  }, []);

  useEffect(() => {
    if (value == null || !hasEntered) return;
    const start = previous.current;
    const delta = value - start;
    const duration = Math.min(1400, Math.max(450, Math.abs(delta) * 2));
    let frame;
    const started = performance.now();
    const tick = (now) => {
      const progress = Math.min((now - started) / duration, 1);
      const eased = 1 - (1 - progress) ** 4;
      setShown(Math.round(start + delta * eased));
      if (progress < 1) frame = requestAnimationFrame(tick);
      else previous.current = value;
    };
    frame = requestAnimationFrame(tick);
    return () => cancelAnimationFrame(frame);
  }, [hasEntered, value]);

  return <span ref={counterRef}>{shown == null ? "—" : shown.toLocaleString("en-NG")}</span>;
}

function useLiveStats() {
  const [stats, setStats] = useState({ events: null, photos: null, connected: false, updatedAt: null });
  useEffect(() => {
    let active = true;
    const refresh = async () => {
      try {
        const response = await fetch(`${API_BASE}/api/v1/public/stats`, { cache: "no-store" });
        if (!response.ok) throw new Error(`Stats endpoint returned ${response.status}`);
        const result = await response.json();
        if (active) setStats({ events: result.events, photos: result.photos, connected: true, updatedAt: new Date(result.updatedAtUtc) });
      } catch {
        if (active) setStats((current) => ({ ...current, connected: false }));
      }
    };
    refresh();
    const intervalId = window.setInterval(refresh, 15000);
    return () => {
      active = false;
      window.clearInterval(intervalId);
    };
  }, []);
  return stats;
}

function EditorialTemplate({ stats, theme }) {
  const [menuOpen, setMenuOpen] = useState(false);
  const session = getSession();

  const closeMenu = () => setMenuOpen(false);

  return (
    <div className={`landing-page theme-${theme}`} data-motion-root>
      <MotionEffects aperture />
      <header className="site-header">
        <a className="wordmark brand-logo-link" href="#top" aria-label="DearMemory home" onClick={closeMenu}>
          <img className="brand-logo" src={theme === "dark" ? "/brand/dearmemory-logo-reversed.svg" : "/brand/dearmemory-logo-primary.svg"} alt="DearMemory" />
        </a>
        <button className="menu-toggle" aria-label="Toggle navigation" aria-expanded={menuOpen} onClick={() => setMenuOpen(!menuOpen)}>
          <span className={menuOpen ? "menu-lines is-open" : "menu-lines"} aria-hidden="true"><i /><i /><i /></span>
        </button>
        <nav className={menuOpen ? "main-nav is-open" : "main-nav"}>
          <a href="#keepsakes" onClick={closeMenu}>The keepsakes</a>
          <a href="#how-it-works" onClick={closeMenu}>How it works</a>
          <a href="#our-story" onClick={closeMenu}>Our story</a>
          <a href="/track" onClick={closeMenu}>Track an order</a>
        </nav>
        <div className="header-actions">
          <a className="header-signin" href={session ? homeFor(session) : "/login"} data-magnetic>{session ? "My account" : "Sign in"}</a>
          <a className="header-cta" href="/shop" data-magnetic>Plan your keepsake <Icon name="arrow" size={17} /></a>
        </div>
      </header>

      <main id="top">
        <section className="hero">
          <div className="hero-copy">
            <p className="eyebrow"><span className="eyebrow-line" /> MADE FOR YOUR ONCE-IN-A-LIFETIME</p>
            <h1 className="hero-title"><span>Hold on to</span><span>the <em>feeling.</em></span></h1>
            <p className="hero-description">The happy tears. The full dance floor. The people who made it yours. Turn every beautiful detail into a keepsake that brings it all back.</p>
            <div className="hero-actions">
              <a className="button button-dark" href="#keepsakes" data-magnetic>Find your keepsake <Icon name="arrow" size={18} /></a>
              <a className="text-link" href="#how-it-works">A little look around <span className="play-icon">▶</span></a>
            </div>
            <div className="hero-note">
              <div className="avatar-stack" aria-hidden="true">
                <img src="https://images.unsplash.com/photo-1534528741775-53994a69daeb?auto=format&fit=crop&w=80&q=75" alt="" />
                <img src="https://images.unsplash.com/photo-1500648767791-00dcc994a43e?auto=format&fit=crop&w=80&q=75" alt="" />
                <img src="https://images.unsplash.com/photo-1531123897727-8f129e1688ce?auto=format&fit=crop&w=80&q=75" alt="" />
              </div>
              <span>Made with love.<br /><strong>Kept for a lifetime.</strong></span>
            </div>
          </div>

          <div className="hero-art" aria-label="A beautifully styled wedding celebration">
            <div className="hero-image-main">
              <img src={photos} alt="An elegant wedding reception, ready for a celebration" fetchPriority="high" />
            </div>
            <div className="image-caption"><span className="caption-dot" /> THE DAY, BEAUTIFULLY KEPT</div>
            <div className="floating-polaroid polaroid-one">
              <img src={couple} alt="A newly married couple celebrating together" />
              <span>the just-married glow</span>
            </div>
            <div className="floating-polaroid polaroid-two">
              <img src={details} alt="Thoughtful details from an event celebration" />
              <span>every little detail</span>
            </div>
            <div className="hero-sticker"><Icon name="heart" size={19} /><span>YOUR STORY,<br />IN PRINT</span></div>
            <div className="hero-index">01 <span /> 04</div>
          </div>
          <div className="hero-bottom-note">FOR THE DAYS YOU NEVER WANT TO FORGET <span>✳</span> MADE TO BE HELD, SHARED &amp; KEPT</div>
        </section>

        <section className="live-strip" aria-label="KeepSake live platform statistics">
          <div className="live-label"><span className={stats.connected ? "live-pulse" : "live-pulse is-offline"} /> LIVE MOMENTS, KEPT FOREVER</div>
          <div className="live-stat"><strong><Counter value={stats.events} /></strong><span>beautiful events</span></div>
          <div className="live-divider" />
          <div className="live-stat"><strong><Counter value={stats.photos} /></strong><span>memories collected</span></div>
          <p className="live-updated">{stats.connected ? "Updating every 15 seconds" : "Connect to DearMemory to see live totals"}</p>
        </section>

        <section className="intro-section section-wrap">
          <div className="section-kicker">A LOVE LETTER TO THE MOMENTS</div>
          <div className="intro-grid">
            <h2>Some days deserve<br />more than a <em>camera roll.</em></h2>
            <div className="intro-copy">
              <p>Your people came together. A hundred little things made the day yours. DearMemory gathers the photographs, voices and feeling—and turns them into something you can hold, give and return to.</p>
              <a className="underlined-link" href="#our-story">Meet your new memory keeper <Icon name="arrow" size={17} /></a>
            </div>
          </div>
          <div className="memory-note"><span className="note-star">✳</span><span>Made for the “remember when?”<br /><em>and the “I wish we could go back.”</em></span></div>
        </section>

        <section className="keepsakes-section" id="keepsakes">
          <div className="section-wrap">
            <div className="section-heading">
              <div><p className="section-kicker">THE GOOD STUFF, MADE TANGIBLE</p><h2>Meet your <em>keepsake.</em></h2></div>
              <p>Thoughtful, personal and made to be passed around the table long after the last song.</p>
            </div>
            <div className="product-grid">
              <article className="product-card product-card-large tilt-card" data-tilt>
                <div className="product-image"><img src={couple} alt="A couple sharing a joyful moment at their wedding" loading="lazy" /><span className="product-number">01 / BEFORE THE DAY</span></div>
                <div className="product-info"><div><h3>The Pre-Event Magazine</h3><p>All the anticipation, all the little details, all your people.</p></div><a href="/shop" aria-label="Explore the Pre-Event Magazine"><Icon name="arrow" /></a></div>
              </article>
              <article className="product-card tilt-card" data-tilt>
                <div className="product-image"><img src={details} alt="An elegant event table with carefully arranged details" loading="lazy" /><span className="product-number">02 / AFTER THE DAY</span></div>
                <div className="product-info"><div><h3>The Post-Event Magazine</h3><p>The stories, speeches and scenes you’ll tell again.</p></div><a href="/shop" aria-label="Explore the Post-Event Magazine"><Icon name="arrow" /></a></div>
              </article>
              <article className="product-card tilt-card" data-tilt>
                <div className="product-image"><img src={photos} alt="A beautiful wedding reception captured for a photobook" loading="lazy" /><span className="product-number">03 / A FOREVER FAVOURITE</span></div>
                <div className="product-info"><div><h3>The Hardcover Photobook</h3><p>Good weight. Beautiful paper. The one you leave out.</p></div><a href="/shop" aria-label="Explore the Hardcover Photobook"><Icon name="arrow" /></a></div>
              </article>
              <article className="product-card tilt-card" data-tilt>
                <div className="product-image"><img src={celebration} alt="Friends celebrating together at an event" loading="lazy" /><span className="product-number">04 / YOUR NEXT ADVENTURE</span></div>
                <div className="product-info"><div><h3>The Travel Book</h3><p>Your faraway days, collected in your own words.</p></div><a href="/shop" aria-label="Explore the Travel Book"><Icon name="arrow" /></a></div>
              </article>
            </div>
          </div>
        </section>

        <section className="how-section section-wrap" id="how-it-works">
          <div className="how-photo"><img src={celebration} alt="Friends gathering to celebrate a special moment" loading="lazy" /><div className="photo-stamp">GOOD<br />TIMES<br /><em>inside</em></div></div>
          <div className="how-content">
            <p className="section-kicker">FROM BIG DAY TO BOOKSHELF</p>
            <h2>Easy as<br /><em>remembering.</em></h2>
            <p className="how-lead">You bring the people and the photos. We’ll take care of making it all feel like you.</p>
            <div className="steps">
              <div className="step"><span>01</span><div><h3>Gather your moments</h3><p>Share your event gallery and invite your guests to add their favourite photos.</p></div><Icon name="camera" size={19} /></div>
              <div className="step"><span>02</span><div><h3>Make it yours</h3><p>Choose your keepsake, shape the story and review a beautifully prepared proof.</p></div><Icon name="sparkles" size={19} /></div>
              <div className="step"><span>03</span><div><h3>Keep the feeling</h3><p>Approve your design and get a book made for slow Sundays and passing around.</p></div><Icon name="book" size={19} /></div>
            </div>
          </div>
        </section>

        <section className="quote-section" id="our-story">
          <div className="quote-flower">✳</div>
          <p className="section-kicker">THE THING ABOUT MEMORIES</p>
          <blockquote>“The best days don’t ask to be perfect.<br />They just ask to be <em>remembered.”</em></blockquote>
          <p className="quote-byline">A little DearMemory philosophy</p>
        </section>

        <section className="closing-section section-wrap" id="begin">
          <div className="closing-photo"><img src={photos} alt="A golden, candlelit celebration table" loading="lazy" /></div>
          <div className="closing-copy">
            <p className="section-kicker">YOUR STORY LOOKS GOOD IN PRINT</p>
            <h2>Let’s make something<br />you’ll <em>keep.</em></h2>
            <p>Start with the moments that matter. We’ll help you turn them into a keepsake that feels like yours.</p>
            <a className="button button-light" href="/shop" data-magnetic>Let’s make your keepsake <Icon name="arrow" size={18} /></a>
            <span className="closing-small">No rush. The good stories are worth telling well.</span>
          </div>
        </section>
      </main>

      <footer className="site-footer">
        <a className="wordmark footer-brand brand-logo-link" href="#top" aria-label="DearMemory home"><img className="brand-logo" src="/brand/dearmemory-monogram-primary.svg" alt="DearMemory" /></a>
        <p>For all the days you want to keep.</p>
        <a className="footer-admin-link" href="/track">Track an order</a>
        <a className="footer-admin-link" href="/login">Sign in</a>
        <span>© {new Date().getFullYear()} DearMemory Studio</span>
      </footer>
    </div>
  );
}

function LandingExperience() {
  const stats = useLiveStats();
  const [settings, setSettings] = useState({ template: "editorial", theme: "light" });

  useEffect(() => {
    let active = true;
    const loadSettings = async () => {
      try {
        const response = await fetch(`${API_BASE}/api/v1/public/site-settings`, { cache: "no-store" });
        if (!response.ok) throw new Error(`Site settings endpoint returned ${response.status}`);
        const result = await response.json();
        if (active) setSettings({
          template: ["editorial", "gallery", "journal"].includes(result.template) ? result.template : "editorial",
          theme: ["light", "dark", "terracotta"].includes(result.theme) ? result.theme : "light",
        });
      } catch {
        if (active) setSettings({ template: "editorial", theme: "light" });
      }
    };
    loadSettings();
    return () => { active = false; };
  }, []);

  if (settings.template === "gallery") return <GalleryTemplate stats={stats} theme={settings.theme} Counter={Counter} />;
  if (settings.template === "journal") return <JournalTemplate stats={stats} theme={settings.theme} Counter={Counter} />;
  return <EditorialTemplate stats={stats} theme={settings.theme} />;
}

const PAGES = {
  "/login": LoginPage,
  "/register": RegisterPage,
  "/forgot-password": ForgotPasswordPage,
  "/reset-password": ResetPasswordPage,
  "/verify-email": VerifyEmailPage,
  "/account": AccountPage,
  "/designer": DesignerPage,
  "/photographer-upload": PhotographerPage,
};

export default function App() {
  const path = window.location.pathname;
  const Page = PAGES[path.replace(/\/$/, "")];
  if (Page) return <Page />;
  if (path.startsWith("/event/")) return <GuestEventPage />;
  if (path.startsWith("/travel-books/")) return <Suspense fallback={<main className="store-message"><h1>Opening your Travel Book studio…</h1></main>}><TravelBookEditor /></Suspense>;
  if (path.startsWith("/photo-studio/")) return <Suspense fallback={<main className="store-message"><h1>Opening the photo studio…</h1></main>}><PhotoStudio /></Suspense>;
  if (/^\/(shop|cart|checkout|track|payment\/verify|receipt\/|product\/)/.test(path)) return <Storefront />;
  return path.startsWith("/admin") ? <AdminApp /> : <LandingExperience />;
}

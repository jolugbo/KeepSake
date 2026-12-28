import "./landing-templates.css";
import { getSession, homeFor } from "./session.js";
import MotionEffects from "./MotionEffects.jsx";

const image = {
  hero: "https://images.unsplash.com/photo-1519741497674-611481863552?auto=format&fit=crop&w=1800&q=88",
  couple: "https://images.unsplash.com/photo-1511285560929-80b456fea0bc?auto=format&fit=crop&w=900&q=85",
  details: "https://images.unsplash.com/photo-1464366400600-7168b8af9bc3?auto=format&fit=crop&w=900&q=85",
  party: "https://images.unsplash.com/photo-1532712938310-34cb3982ef74?auto=format&fit=crop&w=1000&q=85",
};

function LiveStats({ stats, Counter }) {
  return <div className="alt-live-stats"><span className="alt-live-label"><i className={stats.connected ? "is-live" : ""} /> THE MOMENTS WE’VE KEPT</span><strong><Counter value={stats.events} /><small>events</small></strong><strong><Counter value={stats.photos} /><small>memories</small></strong><span className="alt-live-refresh">{stats.connected ? "Live · refreshes every 15 seconds" : "Live totals are temporarily unavailable"}</span></div>;
}

function SignInLink() {
  const session = getSession();
  return <a className="alt-signin" href={session ? homeFor(session) : "/login"} data-magnetic>{session ? "My account" : "Sign in"} <span>↗</span></a>;
}

function TrackOrderLink() {
  return <a className="alt-signin" href="/track">Track an order <span>↗</span></a>;
}

function AltFooter() {
  return <footer className="alt-footer"><a href="/" className="alt-wordmark brand-logo-link" aria-label="DearMemory home"><img className="brand-logo" src="/brand/dearmemory-monogram-primary.svg" alt="DearMemory" /></a><span>For all the days you want to keep.</span><TrackOrderLink /><SignInLink /></footer>;
}

export function GalleryTemplate({ stats, theme, Counter }) {
  return <div className={`landing-page alt-landing gallery-template theme-${theme}`} data-motion-root>
    <MotionEffects aperture />
    <header className="alt-header"><a href="/" className="alt-wordmark brand-logo-link" aria-label="DearMemory home"><img className="brand-logo" src={theme === "dark" ? "/brand/dearmemory-logo-reversed.svg" : "/brand/dearmemory-logo-primary.svg"} alt="DearMemory" /></a><nav><a href="#gallery-products">The keepsakes</a><a href="#gallery-story">Our story</a><a href="#gallery-process">How it works</a><a href="/track">Track an order</a></nav><SignInLink /></header>
    <main>
      <section className="gallery-hero" style={{ "--gallery-image": `url("${image.hero}")` }}>
        <div className="gallery-hero-shade" />
        <div className="gallery-hero-copy"><p className="alt-kicker">YOUR PEOPLE. YOUR DAY. YOUR STORY.</p><h1 className="alt-hero-title"><span>Life happens</span><span>in <em>beautiful</em></span><span>little pieces.</span></h1><p>We gather the photos, voices and in-between moments—and make them something you can hold onto.</p><a className="alt-button" href="/shop" data-magnetic>Find your keepsake <span>↗</span></a></div>
        <div className="gallery-image-note"><span>01 — 04</span><span>THE DAY, HELD CLOSE</span></div>
      </section>
      <LiveStats stats={stats} Counter={Counter} />
      <section className="gallery-intro alt-wrap" id="gallery-story"><div><p className="alt-kicker">NOT JUST ANOTHER PHOTO ALBUM</p><h2>Make room for<br />the <em>whole story.</em></h2></div><p>Every celebration is made of more than its highlights. The familiar faces, the heartfelt toasts, the dance-floor chaos: we help you bring all of it together in one thoughtful keepsake.</p></section>
      <section className="gallery-products alt-wrap" id="gallery-products"><div className="alt-section-heading"><div><p className="alt-kicker">MADE TO BE PASSED AROUND</p><h2>Memories, in <em>good company.</em></h2></div><span>Four ways to keep the feeling.</span></div><div className="gallery-card-grid">
        <article className="gallery-card gallery-card-tall tilt-card" data-tilt><img src={image.couple} alt="A couple celebrating their wedding" loading="lazy" /><div><span>01 / BEFORE THE DAY</span><h3>Pre-Event Magazine</h3></div></article>
        <article className="gallery-card tilt-card" data-tilt><img src={image.details} alt="Elegant details at a celebration" loading="lazy" /><div><span>02 / AFTER THE DAY</span><h3>Post-Event Magazine</h3></div></article>
        <article className="gallery-card tilt-card" data-tilt><img src={image.hero} alt="A candlelit event reception" loading="lazy" /><div><span>03 / FOREVER FAVOURITE</span><h3>Hardcover Photobook</h3></div></article>
        <article className="gallery-card gallery-card-wide tilt-card" data-tilt><img src={image.party} alt="Friends celebrating together" loading="lazy" /><div><span>04 / YOUR NEXT ADVENTURE</span><h3>Travel Book</h3></div></article>
      </div></section>
      <section className="gallery-process alt-wrap" id="gallery-process"><div className="gallery-process-photo"><img src={image.party} alt="A joyful celebration with friends" loading="lazy" /></div><div><p className="alt-kicker">THOUGHTFULLY MADE, FROM START TO FINISH</p><h2>From the first photo<br />to <em>forever.</em></h2><ol><li><b>01</b><span><strong>Gather the good stuff</strong><small>Bring your favourite photos and invite your people to add theirs.</small></span></li><li><b>02</b><span><strong>Shape your story</strong><small>We turn your moments into a design you can review and make your own.</small></span></li><li><b>03</b><span><strong>Keep it close</strong><small>Approve your keepsake and enjoy a story made to live beyond the screen.</small></span></li></ol></div></section>
      <section className="gallery-cta"><p className="alt-kicker">THE DAYS YOU NEVER WANT TO FORGET</p><h2>Let’s make something<br /><em>worth keeping.</em></h2><a className="alt-button" href="/shop" data-magnetic>Start your story <span>↗</span></a></section>
    </main>
    <AltFooter />
  </div>;
}

export function JournalTemplate({ stats, theme, Counter }) {
  return <div className={`landing-page alt-landing journal-template theme-${theme}`} data-motion-root>
    <MotionEffects aperture />
    <header className="alt-header journal-header"><a href="/" className="alt-wordmark brand-logo-link" aria-label="DearMemory home"><img className="brand-logo" src={theme === "dark" ? "/brand/dearmemory-logo-reversed.svg" : "/brand/dearmemory-logo-primary.svg"} alt="DearMemory" /></a><span className="journal-edition">A KEEPSAKE FOR THE IN-BETWEEN</span><TrackOrderLink /><SignInLink /></header>
    <main>
      <section className="journal-hero alt-wrap"><div className="journal-copy"><p className="alt-kicker">THE ART OF REMEMBERING</p><h1 className="alt-hero-title"><span>Some days</span><span>stay with <em>you.</em></span></h1><p>Let’s make sure the photographs, voices and tiny details that made them yours stay with you, too.</p><div className="journal-actions"><a className="alt-button" href="/shop" data-magnetic>Explore keepsakes <span>↗</span></a><a className="journal-text-link" href="#journal-how">How it comes together ↓</a></div></div><div className="journal-hero-image"><img src={image.hero} alt="A warmly lit wedding celebration" fetchPriority="high" /><span>THE NIGHT WE’LL TALK ABOUT FOREVER</span><div className="journal-photo-inset"><img src={image.couple} alt="A couple sharing a joyful moment" /><small>the just-married glow</small></div></div></section>
      <LiveStats stats={stats} Counter={Counter} />
      <section className="journal-note alt-wrap"><span className="journal-note-mark">“</span><div><p>What if the best parts of a day didn’t disappear into a camera roll?</p><span>AN IDEA THAT BECAME KEEPSAKE</span></div></section>
      <section className="journal-products alt-wrap" id="journal-keepsakes"><div className="journal-heading"><p className="alt-kicker">MADE FOR YOUR MILESTONES</p><h2>Pick a way to <em>remember.</em></h2><span>01 — 04</span></div><div className="journal-product-grid">
        <article className="journal-product journal-product-main tilt-card" data-tilt><img src={image.couple} alt="A newly married couple" loading="lazy" /><div><span>01 / THE ANTICIPATION</span><h3>Pre-Event Magazine</h3><p>All the details and people that made the lead-up yours.</p><a href="/shop">Explore this keepsake ↗</a></div></article>
        <article className="journal-product tilt-card" data-tilt><img src={image.details} alt="Beautiful table details" loading="lazy" /><div><span>02 / THE REPLAY</span><h3>Post-Event Magazine</h3><p>Relive the toasts, the dancing and every wonderful surprise.</p><a href="/shop">Explore this keepsake ↗</a></div></article>
        <article className="journal-product tilt-card" data-tilt><img src={image.hero} alt="A wedding reception" loading="lazy" /><div><span>03 / THE HEIRLOOM</span><h3>Hardcover Photobook</h3><p>A beautiful home for the images you’ll return to.</p><a href="/shop">Explore this keepsake ↗</a></div></article>
        <article className="journal-product journal-product-wide tilt-card" data-tilt><img src={image.party} alt="Friends on an unforgettable trip" loading="lazy" /><div><span>04 / THE ADVENTURE</span><h3>Travel Book</h3><p>Collect your faraway days, stories and snapshots in one place.</p><a href="/shop">Explore this keepsake ↗</a></div></article>
      </div></section>
      <section className="journal-how alt-wrap" id="journal-how"><div className="journal-how-heading"><p className="alt-kicker">A LITTLE HELP ALONG THE WAY</p><h2>Simple to start.<br /><em>Lovely to keep.</em></h2></div><div className="journal-steps"><article><span>01</span><h3>Collect the moments</h3><p>Gather the photos and invite friends and family to share their own.</p></article><article><span>02</span><h3>Make it personal</h3><p>Choose your keepsake and review a story shaped around your day.</p></article><article><span>03</span><h3>Keep it forever</h3><p>Approve the final design and welcome your memories into print.</p></article></div></section>
      <section className="journal-end"><img src={image.details} alt="The little details that make a day memorable" loading="lazy" /><div><p className="alt-kicker">FOR THE STORIES THAT DESERVE A SECOND LOOK</p><h2>There’s a little more<br />to <em>your story.</em></h2><a className="alt-button" href="/shop" data-magnetic>Let’s make it tangible <span>↗</span></a></div></section>
    </main>
    <AltFooter />
  </div>;
}

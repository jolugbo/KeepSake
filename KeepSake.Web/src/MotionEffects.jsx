import { useEffect } from "react";

const REVEAL_SELECTORS = [
  ".hero-copy",
  ".hero-art",
  ".live-strip",
  ".intro-grid",
  ".product-card",
  ".how-photo",
  ".how-content",
  ".quote-section",
  ".closing-copy",
  ".gallery-hero-copy",
  ".gallery-intro > *",
  ".gallery-card",
  ".gallery-process > *",
  ".gallery-cta",
  ".journal-copy",
  ".journal-hero-image",
  ".journal-note",
  ".journal-product",
  ".journal-steps article",
  ".journal-end > *",
  ".admin-page-title",
  ".admin-metric",
  ".admin-panel",
  ".product-editor",
  ".template-choice",
  ".theme-choice",
];
export default function MotionEffects({ aperture = false }) {
  useEffect(() => {
    const root = document.querySelector("[data-motion-root]");
    if (!root) return undefined;
    const isAdmin = root.matches(".admin-shell, .admin-login-shell");
    const reducedMotion = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    const observed = new WeakSet();
    const revealObserver = !reducedMotion && "IntersectionObserver" in window
      ? new IntersectionObserver((entries, observer) => {
        entries.forEach((entry) => {
          if (!entry.isIntersecting) return;
          entry.target.classList.add("is-revealed");
          observer.unobserve(entry.target);
        });
      }, { threshold: 0.12, rootMargin: "0px 0px -35px 0px" })
      : null;

    const prepare = () => {
      if (reducedMotion || isAdmin) return;
      root.querySelectorAll(REVEAL_SELECTORS.join(",")).forEach((element, index) => {
        if (observed.has(element)) return;
        observed.add(element);
        element.dataset.reveal = "";
        element.style.setProperty("--reveal-delay", `${(index % 5) * 65}ms`);
        if (revealObserver) revealObserver.observe(element);
        else element.classList.add("is-revealed");
      });
    };

    prepare();
    if (!isAdmin) document.documentElement.classList.add("motion-enabled");
    const mutationObserver = new MutationObserver(prepare);
    mutationObserver.observe(root, { childList: true, subtree: true });

    let frame = 0;
    const updateScroll = () => {
      if (frame) return;
      frame = window.requestAnimationFrame(() => {
        frame = 0;
        const scrollable = document.documentElement.scrollHeight - window.innerHeight;
        const progress = scrollable > 0 ? Math.min(1, Math.max(0, window.scrollY / scrollable)) : 0;
        document.documentElement.style.setProperty("--page-progress", `${progress * 100}%`);
        const hero = root.querySelector(".hero-art, .gallery-hero, .journal-hero-image");
        if (hero && !reducedMotion) {
          const bounds = hero.getBoundingClientRect();
          hero.style.setProperty("--parallax-y", `${Math.max(-12, Math.min(12, (bounds.top - window.innerHeight * 0.35) * -0.025))}px`);
        }
      });
    };

    const movePointer = (event) => {
      const target = event.target instanceof Element ? event.target.closest("[data-magnetic], [data-tilt], .admin-primary-button") : null;
      if (!(target instanceof HTMLElement) || reducedMotion || event.pointerType === "touch") return;
      const bounds = target.getBoundingClientRect();
      const x = (event.clientX - bounds.left) / bounds.width;
      const y = (event.clientY - bounds.top) / bounds.height;
      target.style.setProperty("--pointer-x", `${x * 100}%`);
      target.style.setProperty("--pointer-y", `${y * 100}%`);
      if (target.hasAttribute("data-magnetic") || target.classList.contains("admin-primary-button")) {
        target.style.setProperty("--mag-x", `${(x - 0.5) * 7}px`);
        target.style.setProperty("--mag-y", `${(y - 0.5) * 7}px`);
      }
      if (target.hasAttribute("data-tilt")) {
        target.style.setProperty("--tilt-x", `${(0.5 - y) * 3.2}deg`);
        target.style.setProperty("--tilt-y", `${(x - 0.5) * 3.2}deg`);
        target.classList.add("is-tilting");
      }
    };
    const resetPointer = (event) => {
      const target = event.target instanceof Element ? event.target.closest("[data-magnetic], [data-tilt], .admin-primary-button") : null;
      if (!(target instanceof HTMLElement)) return;
      if (event.relatedTarget instanceof Node && target.contains(event.relatedTarget)) return;
      target.style.removeProperty("--mag-x");
      target.style.removeProperty("--mag-y");
      target.style.removeProperty("--tilt-x");
      target.style.removeProperty("--tilt-y");
      target.classList.remove("is-tilting");
    };

    window.addEventListener("scroll", updateScroll, { passive: true });
    window.addEventListener("resize", updateScroll, { passive: true });
    root.addEventListener("pointermove", movePointer, { passive: true });
    root.addEventListener("pointerout", resetPointer);
    updateScroll();

    return () => {
      mutationObserver.disconnect();
      revealObserver?.disconnect();
      window.removeEventListener("scroll", updateScroll);
      window.removeEventListener("resize", updateScroll);
      root.removeEventListener("pointermove", movePointer);
      root.removeEventListener("pointerout", resetPointer);
      if (frame) window.cancelAnimationFrame(frame);
      if (!isAdmin) document.documentElement.classList.remove("motion-enabled");
      document.documentElement.style.removeProperty("--page-progress");
    };
  }, []);

  return <><div className="scroll-progress" aria-hidden="true" />{aperture && <div className="aperture-transition" aria-hidden="true" />}</>;
}

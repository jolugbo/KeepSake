import { useEffect, useRef, useState } from "react";
import { photoBlob } from "./photo-files.js";

/** Shows a private photo with the user's sign-in. It is fetched only when it scrolls near the screen. */
export default function PhotoImage({ photo, version = "preview", alt }) {
  const holder = useRef(null);
  const [near, setNear] = useState(false);
  const [url, setUrl] = useState("");
  const [failed, setFailed] = useState(false);
  useEffect(() => {
    const observer = new IntersectionObserver(([entry]) => { if (entry.isIntersecting) setNear(true); }, { rootMargin: "300px" });
    observer.observe(holder.current);
    return () => observer.disconnect();
  }, []);
  useEffect(() => {
    if (!near) return undefined;
    let active = true;
    let objectUrl = "";
    setFailed(false);
    photoBlob(photo, version).then((blob) => {
      if (!active) return;
      objectUrl = URL.createObjectURL(blob);
      setUrl(objectUrl);
    }).catch(() => { if (active) setFailed(true); });
    return () => { active = false; if (objectUrl) URL.revokeObjectURL(objectUrl); };
  }, [near, photo.id, photo.editedAt, version]);
  return <span className="photo-image" ref={holder}>{failed ? <small>Could not load</small> : url && <img src={url} alt={alt ?? photo.fileName ?? "Photo"} />}</span>;
}

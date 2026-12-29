import { useEffect, useState } from "react";
import { apiRequest, fileUrl } from "./session.js";

const photo = (id) => `https://images.unsplash.com/${id}?auto=format&fit=crop&w=1000&q=86`;
// Pictures and words for the four starting products, by product type. New kinds use their own.
const LOOKS = [
  { image: photo("photo-1511285560929-80b456fea0bc"), label: "BEFORE THE DAY", text: "All the anticipation, all the little details, all your people." },
  { image: photo("photo-1464366400600-7168b8af9bc3"), label: "AFTER THE DAY", text: "The stories, speeches and scenes you’ll tell again." },
  { image: photo("photo-1519741497674-611481863552"), label: "A FOREVER FAVOURITE", text: "Good weight. Beautiful paper. The one you leave out." },
  { image: photo("photo-1532712938310-34cb3982ef74"), label: "YOUR NEXT ADVENTURE", text: "Your faraway days, collected in your own words." },
];

/** The products on sale, for the cards on the home page. Each card opens its own product. */
export function useHomeProducts() {
  const [products, setProducts] = useState([]);
  useEffect(() => {
    let active = true;
    apiRequest("/api/v1/products").then((items) => {
      if (!active || !Array.isArray(items)) return;
      setProducts(items.map((item, index) => {
        const look = LOOKS[item.type];
        return {
          id: item.id,
          name: item.name,
          href: `/product/${encodeURIComponent(item.id)}`,
          image: item.imageUrl ? fileUrl(item.imageUrl) : (look || LOOKS[index % LOOKS.length]).image,
          label: `${String(index + 1).padStart(2, "0")} / ${look?.label || (item.kindName || "Keepsake").toUpperCase()}`,
          text: look?.text || item.description || "A keepsake made for your story.",
        };
      }));
    }).catch(() => {});
    return () => { active = false; };
  }, []);
  return products;
}

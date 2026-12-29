/** What the customer should do or wait for now. The API says which one applies; "yours" marks the ones that need the customer. */
export const ORDER_ACTIONS = {
  payDeposit: { yours: true, button: "Pay the deposit", title: "Pay the deposit to begin", text: "We start as soon as the 50% deposit is paid. You pay securely with Paystack." },
  sendContent: { yours: true, button: "Send photos and text", title: "Send your photos and text", text: "Add everything you want in your keepsake below, then tell us you are done. You can leave and come back, everything is saved." },
  designBook: { yours: true, button: "Design your book", title: "Design your Travel Book", text: "Lay out your pages in the editor. Send the book for print when every page is ready." },
  waitForDesign: { title: "We are designing your keepsake", text: "There is nothing for you to do now. We will email you when your proof is ready to review." },
  reviewProof: { yours: true, button: "Review your proof", title: "Review your proof", text: "Check every name, date and photo. Approve it, or tell us what to change." },
  waitForDeliveryCost: { title: "Your design is final", text: "We are working out the delivery cost. We will email you the balance to pay, with delivery included." },
  payBalance: { yours: true, button: "Pay the balance", title: "Pay the balance", text: "Your keepsake goes to print as soon as the balance is paid." },
  waitForPrint: { title: "Paid in full", text: "Your order is next in line for printing. We will email you when printing starts." },
  printing: { title: "Your keepsake is being printed", text: "We will email you when it is on its way." },
  sent: { title: "Your keepsake is on its way", text: "It has been sent to your delivery address." },
  completed: { title: "Your order is complete", text: "Thank you for letting us make your keepsake." },
  cancelled: { title: "This order was cancelled", text: "Contact us if you have questions about it or about a payment." },
};

export const formatMoney = (value, currency = "NGN") => new Intl.NumberFormat("en-NG", { style: "currency", currency, maximumFractionDigits: 2 }).format(Number(value) || 0);
export const formatDate = (value) => value ? new Date(value).toLocaleDateString("en-GB", { dateStyle: "medium" }) : "";

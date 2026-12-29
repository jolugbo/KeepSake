import "./payment-receipt.css";

const formatMoney = (value, currency) => new Intl.NumberFormat("en-NG", { style: "currency", currency: currency || "NGN" }).format(Number(value) || 0);
const formatDate = (value) => new Date(value).toLocaleString("en-NG", { dateStyle: "long", timeStyle: "short" });
const PAYMENT_NAMES = { Deposit: "50% deposit", Balance: "Balance" };

/** The branded receipt, shown right after payment and again from its own link. It prints on one A4 page. */
export default function PaymentReceipt({ receipt, orderHref }) {
  const money = (value) => formatMoney(value, receipt.currency);
  const items = receipt.items || [];
  const paidInFull = Number(receipt.balanceRemaining) <= 0;
  return <>
    <article className="receipt-card" aria-label="Payment receipt">
      <header className="receipt-banner">
        <img src="/brand/dearmemory-logo-reversed.svg" alt="DearMemory" />
        <div><strong>Payment receipt</strong><span>{formatDate(receipt.paidAt)}</span></div>
      </header>
      <div className="receipt-body">
        <h1>Thank you, {receipt.customerName}.</h1>
        <p className="receipt-intro">{paidInFull ? "Your order is now paid in full." : receipt.purpose === "Deposit" ? "Your deposit is confirmed." : "We received your payment."}</p>
        <div className="receipt-amount">
          <div><span>{PAYMENT_NAMES[receipt.purpose] || "Payment"} paid</span><strong>{money(receipt.amount)}</strong></div>
          <span className="receipt-paid">✓ Confirmed</span>
        </div>
        <h2>Your order</h2>
        <ul className="receipt-items">{items.map((item, index) => <li key={index}>
          <div><strong>{item.name}</strong><span>{item.option ? `${item.option}, quantity ${item.quantity}` : `Quantity ${item.quantity}`}</span></div><strong>{money(item.lineTotal)}</strong>
        </li>)}</ul>
        <dl className="receipt-totals">
          {receipt.discountAmount > 0 && <div><dt>Event discount</dt><dd>−{money(receipt.discountAmount)}</dd></div>}
          {receipt.deliveryCost > 0 && <div><dt>Delivery</dt><dd>{money(receipt.deliveryCost)}</dd></div>}
          <div><dt>Order total</dt><dd>{money(receipt.orderTotal)}</dd></div>
          {receipt.paidEarlier > 0 && <div><dt>Paid earlier</dt><dd>−{money(receipt.paidEarlier)}</dd></div>}
          <div><dt>This payment</dt><dd>−{money(receipt.amount)}</dd></div>
          <div className="receipt-balance"><dt>Balance remaining</dt><dd>{money(receipt.balanceRemaining)}</dd></div>
        </dl>
        <dl className="receipt-references">
          <div><dt>Order number</dt><dd>{receipt.orderNumber}</dd></div>
          {receipt.eventName && <div><dt>Event</dt><dd>{receipt.eventName}</dd></div>}
          <div className="receipt-reference"><dt>Receipt reference</dt><dd>{receipt.reference}</dd></div>
        </dl>
      </div>
      <footer className="receipt-footer"><p>For all the days you want to keep.</p><span>{receipt.purpose === "Deposit" ? "Prices include VAT. Delivery is added to the balance." : "Prices include VAT."}</span></footer>
    </article>
    <div className="receipt-actions"><a className="store-button" href={orderHref}>{receipt.purpose === "Deposit" ? "Continue to your order" : "See your order"}</a><button className="account-button" type="button" onClick={() => window.print()}>Print or save as PDF</button></div>
  </>;
}

# KeepSake Web

React/Vite landing page for the KeepSake events and keepsakes platform.

## Run locally

1. Start the PostgreSQL database and API first.
2. From this folder, install dependencies and start Vite:

   ```powershell
   npm install
   npm run dev
   ```

3. Open the URL printed by Vite (normally `http://localhost:5173`).

The page reads live counts from `GET /api/v1/public/stats` every 15 seconds. The default API URL is `https://localhost:7034` to avoid the browser blocking the API's HTTP-to-HTTPS redirect. Start the API with its `https` launch profile and trust the local development certificate. Set `VITE_API_BASE_URL` in a `.env` file if the API uses a different base URL. Add any deployed frontend origin to `Cors:AllowedOrigins` in the API configuration.

Photography is loaded from Unsplash URLs and requires an internet connection.

## Admin workspace

Open `/admin` on the Vite site and sign in with an API account assigned the `Admin` or `SuperAdmin` role. No administrator account is seeded; an initial administrator must be provisioned by an existing database administrator. The workspace provides order status management, event management, user role assignment, product and price-rule editing, operational reports, email configuration status, and **Site design** settings.

Use **Sign out** in the lower-left of the admin sidebar to clear the current browser session.

The Site design page offers three landing-page layouts (The Keepsake Edit, The Celebration Gallery, and The Memory Journal) and three palettes (Soft light, After hours, and Terracotta & teal). Published choices are stored in PostgreSQL and read by the public page on load. The palettes are designed to retain clear text and action contrast, guided by the supplied Figma color-combinations resource.

## Email notifications

Order-received, order-status, and verified-payment receipt emails are sent only when SMTP is configured. Set these environment variables for the API process (or use .NET user secrets locally); do not commit SMTP credentials:

```text
Email__Smtp__Host
Email__Smtp__Port
Email__Smtp__Username
Email__Smtp__Password
Email__FromAddress
Email__FromName
```

Port defaults to `587`. Delivery uses STARTTLS when available. The admin workspace reports whether the required settings are present; successful delivery still depends on valid provider credentials and an authorized sender address.

## Customer shopping and payments

- Open `/shop` for the four active keepsakes; each product has a detail page with available price-rule options and a live estimate.
- The basket persists in the browser. Checkout creates a guest order, calculates all prices again on the API, records the selected options, and requests a 50% deposit.
- Customers are redirected to Paystack-hosted checkout. KeepSake only marks the deposit or balance paid after server-to-server Paystack verification. The Paystack webhook endpoint is `POST /api/v1/payments/webhook`; register this exact HTTPS URL in the Paystack dashboard.
- After checkout, the customer receives a secure tracking link. The order page shows order status, items, payment history, and a balance-payment action after the deposit is confirmed. Successful payments have a printable receipt page.
- `GET /api/v1/payments/verify?reference=...` verifies a Paystack reference and is used by the browser return page. A callback is not treated as proof of payment by itself.

Configure these API environment variables (or .NET user secrets) before testing Paystack:

```text
Paystack__SecretKey
Paystack__Currency=NGN
Paystack__CallbackUrl=https://your-frontend-domain/payment/verify
Frontend__BaseUrl=https://your-frontend-domain
```

Use Paystack **test** keys with Paystack test mode during acceptance testing. Configure the matching live key only for production. The API applies its database migrations at startup, including the customer/contact, order-option, and payment-currency fields. Ensure the API database role can apply migrations before restarting the API.

## Production inputs still required

- Paystack account approval, test/live secret keys, and the production HTTPS webhook and frontend callback URLs.
- SMTP provider credentials, verified sender/domain, and the customer-support reply-to address.
- Final product descriptions, product photography/hosting rights, and the real price-option catalogue. Currently active `PriceRule` rows are presented as independently selectable add-ons; options that need numeric values (page count, size, number of copies, paper, etc.) need explicit modeling and validation.
- Delivery coverage, fulfillment address fields, delivery methods and fees, taxes/VAT, and whether those costs are included before the deposit or quoted afterward. The current checkout does not collect a postal address or charge delivery/tax.
- Confirmed deposit/balance terms, payment due dates, cancellation/refund policy, production milestones, and customer-facing order status wording.
- Production hosting/domain, TLS certificates, `Cors:AllowedOrigins`, database backups/monitoring, and production JWT signing key. Keep all secrets in the hosting provider's secret store, not committed configuration.
- Legal/privacy/terms text and consent requirements for collecting customer details and photos.

Admin reports count payment records that Paystack has verified; they are not accounting or settlement reconciliation. Sign out removes the JWT from this browser session; issued JWTs remain valid until their configured expiry, so production deployments should use a short expiry and may add server-side token revocation if immediate revocation is required.

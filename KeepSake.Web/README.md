# DearMemory Web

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

## Start again with an empty test database

Stop the API, then run this from the `KeepSake.API` folder:

```powershell
dotnet run --launch-profile https -- --reset-database
```

It deletes the whole database, applies every migration, adds the starting products and prices, creates the first SuperAdmin and exits. It refuses to run outside Development or on a database that is not on this computer. Uploaded files in `App_Data` and `wwwroot/event-photos` are not removed.

To set the SuperAdmin once, from the same folder:

```powershell
dotnet user-secrets set "SeedAdmin:Email" "you@example.com"
dotnet user-secrets set "SeedAdmin:Password" "your password"
```

The database password is not stored in `appsettings.json`. Set the full connection string once, from the same folder, and the API will use it instead:

```powershell
dotnet user-secrets set "ConnectionStrings:KeepSakeDb" "Host=localhost;Port=5432;Database=keepsake;Username=postgres;Password=your password"
```

On a server, set the environment variable `ConnectionStrings__KeepSakeDb` instead. Swagger (`/swagger`) is only available when `ASPNETCORE_ENVIRONMENT` is `Development`.

## How an order moves

The rules are in `KeepSake.API/Services/OrderFlow.cs`. Most steps happen by themselves; the team does the ones marked "team".

| Status | Next step | Who |
| --- | --- | --- |
| WaitingForDeposit | Pay the 50% deposit. Photos can already be added and edited | Customer |
| WaitingForContent | Send photos and text, then press **I've sent everything** | Customer |
| InDesign | Choose a designer, upload a proof of each product; for a Travel Book the customer designs it | Team, designer or customer |
| ProofReview | Approve each product's proof or ask for changes (sign-in needed) | Customer |
| BalanceDue | Enter the delivery cost, which emails the balance; then pay it | Team, then customer |
| ReadyToPrint, Printing, Sent | Mark as printing, sent, completed | Team |
| Completed, Cancelled | None | |

- Orders with only a Travel Book or guest copies skip the steps they do not need.
- Printing is refused until every design is approved and the balance with delivery is paid. A payment made outside the website cannot be recorded yet, so such an order cannot be printed.
- **Order page**: one page per order with a progress line and one next step. Emails open it with a private link (`/track?token=...`, only a hash is stored); signed-in customers use `/order/{id}`. The private link allows payments, photos, text and the Travel Book. Proofs can be seen and approved only after signing in; the page emails a link to set a password.
- **Find my order** (`/track` without a link) emails a new link when the order number and email address match.
- **Admin, Overview**: lists what the team has to do, one button per order, and says which email it sends. **Correct a mistake** in the order details moves an order one step back, reopens an approved proof or a Travel Book, and cancels or restores an order.
- `/quote` and `/help` store questions and quote requests, shown on the Overview until marked as answered.
- The `RebuildOrderFlow` migration moves existing orders to the matching new status at startup. Back up the database first.

## Accounts and sign-in

Everyone signs in at `/login` and lands in their own workspace. Links in emails go through `/login?next=...`, or open the order page directly.

| Role | Workspace | What they can do |
| --- | --- | --- |
| SuperAdmin, Admin | `/admin` | Orders, designers, proofs, events, products, emails, reports, site design. Only a SuperAdmin can grant or change admin access. |
| Owner (default for new accounts) | `/account`, `/photo-studio/...` | Their own orders, payments, proofs, Travel Books and events, including photo uploads, photo editing and guest photo approval. |
| Guest | `/account` | Their own orders, payments, proofs and Travel Books. |
| Designer | `/designer`, `/photo-studio/{orderId}` | Orders assigned to them, without customer contact or delivery details: the customer's text and photos, the photo studio, and proof uploads. |

- New accounts are Owner accounts, which can do everything a customer needs. An admin can add a user of any type in **Users**; the person gets an email with a 24-hour link to set their own password, and the list offers **Resend invitation** until they do. Only a SuperAdmin can add an Admin or SuperAdmin. The API creates the first SuperAdmin at startup from `SeedAdmin:Email` and `SeedAdmin:Password`, and only while no SuperAdmin exists. Keep both in .NET user secrets or environment variables, never in a committed file.
- Checkout still works without an account. When someone confirms their email address or sets a password through an emailed link, earlier guest orders placed with it move into their account.
- Changing a password or role, or signing out, ends the person's existing sessions.

## Admin workspace

- **Products**: add a new kind of keepsake or another version of an existing one; edit options, prices, launch prices, picture, order quantities and availability. A product with no price option shows "Price to be confirmed" and cannot be ordered. Travel Book options need a page count from 8 to 48 in multiples of four, because customers design them in the editor.
- **Orders**: every order with its step, designer, proofs per product, payments and delivery cost. Only the customer who placed the order can approve a proof.
- **Emails**: see every email with the mail server's answer, retry failures, send a test, and set the address for business alerts.
- **Site design**: three landing-page layouts. DearMemory's supplied logo variants and Alegreya/Fira Sans fonts are served from `public/brand`; the palette is Navy `#1F2A4D`, Plum `#8A3F7A`, Orchid `#C894BC`, Ink `#121A33`, Ash `#5B6378`, and Lilac mist `#F4EEF3`.

## Event guest experience

- Open the owner's order and choose **Create event page**: the customer becomes the owner, and gets an account if they have none. Admin → Events can also create one. Set its guest keepsake discount (0–99.99%), and publish it. New events default to the admin-configured guest discount (10% by default).
- Use **Guest tools** on the event row to download its QR code or open the guest page. The QR code points to `/event/{guestCode}` on the current frontend origin.
- Guests can browse the event’s approved gallery, submit up to 30 JPEG/PNG/WebP photos at a time (20 MB each), and order copies without creating an account.
- Guests can only order copies of designs the owner has approved. A copy skips the design steps: deposit, balance with delivery, printing. Admins open the original design from the copy's order.
- New guest photos are private from the gallery until an administrator (in **Guest tools**) or the event owner (in **My events**) approves them. Anonymous uploads are limited to 600 per internet address every 10 minutes, because guests at a venue usually share one.
- The guest basket carries the event into checkout. The API recalculates the event discount and final deposit; the browser’s displayed price is only an estimate.
- Uploaded files are written to `KeepSake.API/wwwroot/event-photos` by default and served by the API. Set `PhotoStorage__Path` to use another local persistent directory; this local-disk implementation is intended for development or a single server with durable storage.
- The API applies the `AddEventGuestExperience` migration at startup to add per-event discount settings.

The guest-code link is an unlisted public link, not an access-controlled customer account. Anyone with the QR/link can view the published guest page and submit photos. Only new events receive a 128-bit random guest code; any pre-existing shorter codes are unchanged.

## Photos and text for the designer

- Customers send photos and text on their order page. They upload many JPEG, PNG or WebP photos at once (50 MB and 100 megapixels each, 1,000 per order or event), say what should be done to them, and write the text for the keepsake.
- Nothing is sent until the customer presses **Send**. Before that, every photo is listed with its own request, and one request can be filled in for all of them.
- **Word documents** (.docx, up to 100 MB, 20 per order or event): `word-document.js` takes the photos out in the browser and puts each request with its photo. It reads text under a photo, beside it in a table row, above it when the document starts with text and ends with a photo, and Word comments on a photo. The customer checks the result before sending. Text that belongs to no photo becomes general notes. The document itself is stored next to the photos for the designer. Old `.doc` files and documents with macros are refused. Word often shrinks photos, so small ones are flagged.
- **Before the deposit** customers can add up to 100 photos, edit them in the photo studio and save. The edited photo cannot be downloaded at full size until a payment on the order has succeeded (the API answers 402); they see a small preview. For an event's library, a paid order linked to the event opens the downloads. The rule is `EditsLockedAsync` in `PhotoLibrary.cs`. Photographer links and "new photos" emails also wait for the deposit. A customer can still download their own originals.
- Checkout offers **Add and edit my photos first**, which places the order without starting a payment.
- Owners with an event page can also upload to that event's photo library in **My events**. An order uses the library once the owner chooses the event on the order.
- The library filters by uploader and state, and flags photos under 1200 × 1800 pixels as small for print.
- These uploads never appear on the guest page. They are stored in `KeepSake.API/App_Data/photos` (set `PrivatePhotoStorage__Path` to move them; include the folder in backups) and served only to the customer, the assigned designer and admins.
- The photo studio (`/photo-studio/{orderId}`, or `/photo-studio/event/{eventId}` for an event's owner) is open to the assigned designer, admins and the customer, who can also use the order's private link. They share one edited version per photo: a save on top of someone else's newer version is refused, and the other side is emailed. It is built on Fabric.js: light and colour sliders, looks, crop, turn, mirror, straighten, spot removal, text, shapes, drawing, undo and redo. Saving repeats the steps on the full-size original. The original file is kept, the steps can be reopened, and the customer can compare versions and ask for another change.
- **Invite your photographer** creates a private upload link for an event's library or for one order, sent by email or copied. No account is needed. A link takes up to 500 photos, works until 60 days after the event (or after today, if later), and can be turned off. Only a hash of it is stored. Photos arrive as "use as it is" until the owner asks for editing.
- Edited photos are RGB JPEGs (PNG for PNG originals). HEIC and RAW files are not supported.
- The API applies the `AddPhotoIntakeAndEditing`, `AddPhotographerInvites`, `AddCustomerPhotoEdits` and `AddPhotoDocuments` migrations at startup.

## Travel Book editor

- A customer opens the order page and selects **Open the Travel Book editor** after the deposit is paid. The order must contain a Travel Book product.
- The Fabric.js editor presents portrait pages at the requested 8.25 × 11.85 inch trim ratio, with a 1 mm safe-area guide. A purchased 24-, 36-, or 48-page package fixes the editor's page count.
- Twenty templates are available. Customers can arrange canvas objects, edit text using Alegreya and Fira Sans, add photos from the order and the event library, and upload JPEG/PNG/WebP photos up to 50 MB.
- Page designs autosave to PostgreSQL as Fabric JSON. Customers can download a custom-trim PDF preview or submit the book for hardcopy printing. Submission requires every page to be saved and locks further editing.
- Admin → **Print queue** lists submissions and provides a downloadable print PDF. Submission also sends an email when SMTP is configured.
- The API applies the `AddTravelBookEditorWorkflow` migration at startup. Existing Travel Books default to 24 pages and draft status.

### The print PDF

Admins download it from **Print queue** or from the order. The browser makes it (`travel-book-print.js`), so it needs no extra server software. The customer's **Download digital PDF** (`travel-book-export.js`) is a separate RGB copy for screens.

- Pages are 8.25 × 11.85 inch trim with 1 mm bleed on every side, marked as the PDF's trim and bleed boxes. Backgrounds and anything that crosses the edge run into the bleed. A photo that stops exactly at the edge is mirrored into it.
- Everything is CMYK. Text is 1200 dpi in one ink colour, and black text uses black ink only. Frames and shapes are vectors. Photos keep the pixels the customer uploaded and are not enlarged to 1200 dpi, because that adds no detail.
- After the download, admins see a list of things to check: photos under 300 dpi, text closer than 1 mm to the edge, template text that is still there, and blank pages. If a photo cannot be loaded, no file is made.
- The file is laid out as PDF/X-4. It has not been through a commercial preflight tool: have the printer check the first one. A 24-page book full of large photos can be over 300 MB and take a minute or two.
- **To change the size, bleed, margin or resolution, edit `src/print-spec.js`.** To use the printer's own colour profile, put it in `public/print` and name it there. The current one is for coated paper (FOGRA39).
- Cover, spine and page imposition are not in the file. Every page is a single page in reading order.
- `src/vendor/lcms` is a copy of Little CMS, which converts the colours.

## Email notifications

Emails are written to the `EmailMessages` table together with the change that caused them, and a background service sends them. A slow or failed mail server never delays checkout. Failures are retried after 1 minute, 5 minutes, 30 minutes, 2 hours and 6 hours, then marked failed; a refused recipient is marked failed at once. Admins can retry from **Emails**.

Emails cover: welcome and address confirmation, password reset and change, access changes, order received, payment receipts, every order status, designer assignment, proof ready, proof approved or changes requested, Travel Book submission, event page published, guest photos to review (at most hourly per event), new photos for the designer, edited photos for the customer, photo change requests, new order links, links to set a password, reopened proofs and Travel Books, questions and quote requests, photographer invitations and uploads, and business alerts for orders, payments, proofs and submissions.

Set these for the API process (or use .NET user secrets locally); do not commit credentials:

```text
Email__Smtp__Host
Email__Smtp__Port          # 587 uses STARTTLS, 465 uses TLS from the start
Email__Smtp__Username
Email__Smtp__Password
Email__FromAddress
Email__FromName
Frontend__BaseUrl          # public website address, used in email links
```

- "Accepted" in the admin list means the mail server took the email. The recipient's provider can still put it in spam or refuse it later.
- The sender domain needs SPF, DKIM and DMARC records that match the mail service. Yahoo and Gmail filter senders without them.
- While `Frontend:BaseUrl` points to localhost, emails show page paths as text, because links to a private computer do not work for customers and look suspicious to spam filters.

## Customer shopping and payments

- Open `/shop` for every product on sale. The starting catalogue is Pre-Event Magazine, Post-Event Magazine, Hardcover Event Photobook, and Travel Book. Hardcover products offer 24/36/48-page options; Pre-Event Magazine offers 12/16/20 pages at per-copy prices and a 100-copy minimum.
- Products, options and prices are stored in PostgreSQL and edited in Admin → Products. On first start, the API moves the earlier built-in options and any edited prices into the `ProductOptions` table. Launch start and end dates are unset until the go-live date is known. All prices include VAT. Delivery is a separate cost. The API recalculates prices and quantity limits at checkout.
- Post-Event Magazine shows "Price to be confirmed" with **Request a quote**, and cannot be ordered until an admin adds a price option. Pre-Event Magazine has a minimum of 100 copies. Its maximum is also 100 until the client sends prices for larger quantities; raise **Most per order** in Admin → Products then. Every copy count in one order uses the same per-copy price.
- The basket persists in the browser. Checkout creates a guest order, calculates all prices again on the API, records the selected page count, applies event guest discount, and requests a 50% deposit.
- Customers are redirected to Paystack-hosted checkout. KeepSake only marks the deposit or balance paid after server-to-server Paystack verification. The Paystack webhook endpoint is `POST /api/v1/payments/webhook`; register this exact HTTPS URL in the Paystack dashboard.
- Delivery is added to the balance by an admin once every design is approved. Successful payments have a printable receipt page with the DearMemory logo, the items, the amount paid and the balance remaining (`PaymentReceipt.jsx`). The receipt email shows the same figures; its logo is `KeepSake.API/Assets/dearmemory-logo-email.png`, which is attached to the message so it does not depend on the site address.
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
- SPF, DKIM and DMARC records for the sender domain, and a public `Frontend:BaseUrl`.
- Product photography/hosting rights, final fulfillment wording, and confirmation of the actual launch start/end dates. Catalog prices are VAT-inclusive; delivery is entered per order by an admin.
- Confirmed deposit/balance terms, payment due dates, cancellation/refund policy, production milestones.
- Production hosting/domain, TLS certificates, `Cors:AllowedOrigins`, database backups/monitoring, and a production `Jwt__Key` of at least 32 bytes. In development the API creates its own key in `App_Data`; in production it will not start without one. Keep all secrets in the hosting provider's secret store, not committed configuration.
- Legal/privacy/terms text and consent requirements for collecting customer details and photos.
- Production photo storage (for example S3, Azure Blob Storage, or another durable media provider), retention/deletion policy, image moderation responsibility, and any upload anti-abuse/CAPTCHA requirements. The current storage is local disk; do not rely on an ephemeral container filesystem.
- Configure trusted forwarded headers when deployed behind a reverse proxy so guest photo rate limits use the real client IP; the current limit is an initial baseline, not a substitute for production abuse monitoring.
- Confirm discount eligibility and any redemption limits; the admin can configure a default 10% guest discount and a per-event override.
- Confirm the cover and spine layout, binding constraints and the printer's colour profile, and have the printer approve a test print of a Travel Book.
- Proofs that designers upload are not converted for print. **Check print file** on an approved proof (`POST /api/v1/proofs/{id}/print-file`) checks its page size, page count, photo resolution and photo colours. It does not check fonts or the colours of text and shapes. The limits are in `PrintPreflight.cs`; keep the size and bleed there the same as in `src/print-spec.js`.

Admin reports count payment records that Paystack has verified; they are not accounting or settlement reconciliation. Signing out ends the session on the server as well.

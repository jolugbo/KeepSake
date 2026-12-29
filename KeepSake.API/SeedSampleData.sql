-- Development/test sample data for KeepSake.
-- Register a user with the email test-owner@example.com through
-- POST /api/v1/auth/register before running this script.
-- Run against the `keepsake` database after the API has applied its migrations.
-- Safe to re-run: the fixed sample IDs are updated rather than duplicated.

BEGIN;

DO $$
DECLARE
    owner_id text;
    designer_id text;
    event_wedding uuid := '10000000-0000-0000-0000-000000000001';
    event_birthday uuid := '10000000-0000-0000-0000-000000000002';
    product_pre uuid := '20000000-0000-0000-0000-000000000001';
    product_post uuid := '20000000-0000-0000-0000-000000000002';
    product_photo uuid := '20000000-0000-0000-0000-000000000003';
    product_travel uuid := '20000000-0000-0000-0000-000000000004';
    order_deposit uuid := '30000000-0000-0000-0000-000000000001';
    order_completed uuid := '30000000-0000-0000-0000-000000000002';
    book_id uuid := '40000000-0000-0000-0000-000000000001';
BEGIN
    SELECT "Id" INTO owner_id
    FROM "AspNetUsers"
    WHERE lower("Email") = lower('test-owner@example.com')
    LIMIT 1;

    IF owner_id IS NULL THEN
        RAISE EXCEPTION
            'Register test-owner@example.com using POST /api/v1/auth/register before running this script.';
    END IF;

    SELECT "Id" INTO designer_id
    FROM "AspNetUsers"
    WHERE lower("Email") = lower('test-designer@example.com')
    LIMIT 1;
    designer_id := COALESCE(designer_id, owner_id);

    SELECT "Id" INTO product_pre FROM "Products" WHERE "Type" = 0 ORDER BY "CreatedAt" LIMIT 1;
    IF product_pre IS NULL THEN
        product_pre := '20000000-0000-0000-0000-000000000001';
        INSERT INTO "Products" ("Id", "Type", "Name", "Description", "IsActive", "BasePrice", "CreatedAt")
        VALUES (product_pre, 0, 'Pre-Event Magazine', 'A keepsake magazine prepared before the event.', true, 25000.00, now());
    ELSE
        UPDATE "Products" SET "Name" = 'Pre-Event Magazine', "BasePrice" = 25000.00, "IsActive" = true, "UpdatedAt" = now()
        WHERE "Id" = product_pre;
    END IF;

    SELECT "Id" INTO product_post FROM "Products" WHERE "Type" = 1 ORDER BY "CreatedAt" LIMIT 1;
    IF product_post IS NULL THEN
        product_post := '20000000-0000-0000-0000-000000000002';
        INSERT INTO "Products" ("Id", "Type", "Name", "Description", "IsActive", "BasePrice", "CreatedAt")
        VALUES (product_post, 1, 'Post-Event Magazine', 'A photo and story magazine after the event.', true, 30000.00, now());
    ELSE
        UPDATE "Products" SET "Name" = 'Post-Event Magazine', "BasePrice" = 30000.00, "IsActive" = true, "UpdatedAt" = now()
        WHERE "Id" = product_post;
    END IF;

    SELECT "Id" INTO product_photo FROM "Products" WHERE "Type" = 2 ORDER BY "CreatedAt" LIMIT 1;
    IF product_photo IS NULL THEN
        product_photo := '20000000-0000-0000-0000-000000000003';
        INSERT INTO "Products" ("Id", "Type", "Name", "Description", "IsActive", "BasePrice", "CreatedAt")
        VALUES (product_photo, 2, 'Hardcover Event Photobook', 'A premium hardcover photo book.', true, 45000.00, now());
    ELSE
        UPDATE "Products" SET "Name" = 'Hardcover Event Photobook', "BasePrice" = 45000.00, "IsActive" = true, "UpdatedAt" = now()
        WHERE "Id" = product_photo;
    END IF;

    SELECT "Id" INTO product_travel FROM "Products" WHERE "Type" = 3 ORDER BY "CreatedAt" LIMIT 1;
    IF product_travel IS NULL THEN
        product_travel := '20000000-0000-0000-0000-000000000004';
        INSERT INTO "Products" ("Id", "Type", "Name", "Description", "IsActive", "BasePrice", "CreatedAt")
        VALUES (product_travel, 3, 'Travel Book', 'A customizable travel keepsake book.', true, 40000.00, now());
    ELSE
        UPDATE "Products" SET "Name" = 'Travel Book', "BasePrice" = 40000.00, "IsActive" = true, "UpdatedAt" = now()
        WHERE "Id" = product_travel;
    END IF;

    INSERT INTO "PriceRules"
        ("Id", "ProductId", "Name", "Parameter", "PriceAdjustment", "IsActive", "CreatedAt", "UpdatedAt")
    VALUES
        ('21000000-0000-0000-0000-000000000001', product_photo, 'Premium cover', 'cover=linen', 5000.00, true, now(), NULL),
        ('21000000-0000-0000-0000-000000000002', product_travel, 'Extra pages', 'pages=10', 7500.00, true, now(), NULL)
    ON CONFLICT ("Id") DO UPDATE SET
        "ProductId" = EXCLUDED."ProductId",
        "Name" = EXCLUDED."Name",
        "Parameter" = EXCLUDED."Parameter",
        "PriceAdjustment" = EXCLUDED."PriceAdjustment",
        "IsActive" = EXCLUDED."IsActive",
        "UpdatedAt" = now();

    INSERT INTO "Events"
        ("Id", "Name", "Description", "EventDate", "ContentDeadline", "ProofDeadline",
         "Status", "OwnerId", "GuestCode", "CreatedAt", "UpdatedAt")
    VALUES
        (event_wedding, 'Amina & Tunde Wedding', 'Sample wedding event for end-to-end testing.',
         now() + interval '45 days', now() + interval '20 days', now() + interval '35 days',
         1, owner_id, 'WED2026KS1', now(), NULL),
        (event_birthday, 'Maya’s 30th Birthday', 'Sample birthday celebration and guest gallery.',
         now() + interval '75 days', now() + interval '45 days', now() + interval '65 days',
         1, owner_id, 'BDAY2026KS', now(), NULL)
    ON CONFLICT ("Id") DO UPDATE SET
        "Name" = EXCLUDED."Name",
        "Description" = EXCLUDED."Description",
        "EventDate" = EXCLUDED."EventDate",
        "ContentDeadline" = EXCLUDED."ContentDeadline",
        "ProofDeadline" = EXCLUDED."ProofDeadline",
        "Status" = EXCLUDED."Status",
        "OwnerId" = EXCLUDED."OwnerId",
        "GuestCode" = EXCLUDED."GuestCode",
        "UpdatedAt" = now();

    INSERT INTO "Orders"
        ("Id", "OrderNumber", "CustomerId", "EventId", "Status", "Subtotal", "DiscountAmount",
         "TotalAmount", "DepositAmount", "BalanceAmount", "GuestOrder", "CreatedAt", "UpdatedAt")
    VALUES
        (order_deposit, 'KS-SAMPLE-2026-000001', owner_id, event_wedding, 3, 75000.00, 0.00,
         75000.00, 37500.00, 37500.00, false, now(), NULL),
        (order_completed, 'KS-SAMPLE-2026-000002', owner_id, event_birthday, 8, 85000.00, 8500.00,
         76500.00, 38250.00, 38250.00, true, now() - interval '14 days', NULL)
    ON CONFLICT ("Id") DO UPDATE SET
        "OrderNumber" = EXCLUDED."OrderNumber",
        "CustomerId" = EXCLUDED."CustomerId",
        "EventId" = EXCLUDED."EventId",
        "Status" = EXCLUDED."Status",
        "Subtotal" = EXCLUDED."Subtotal",
        "DiscountAmount" = EXCLUDED."DiscountAmount",
        "TotalAmount" = EXCLUDED."TotalAmount",
        "DepositAmount" = EXCLUDED."DepositAmount",
        "BalanceAmount" = EXCLUDED."BalanceAmount",
        "GuestOrder" = EXCLUDED."GuestOrder",
        "UpdatedAt" = now();

    INSERT INTO "OrderItems"
        ("Id", "OrderId", "ProductId", "ProductName", "Quantity", "UnitPrice", "LineTotal", "OptionsJson", "DesignKind", "CreatedAt", "UpdatedAt")
    VALUES
        ('31000000-0000-0000-0000-000000000001', order_deposit, product_pre, 'Pre-Event Magazine', 1, 25000.00, 25000.00, '[]', 0, now(), NULL),
        ('31000000-0000-0000-0000-000000000002', order_deposit, product_photo, 'Hardcover Event Photobook', 1, 50000.00, 50000.00, '[]', 0, now(), NULL),
        ('31000000-0000-0000-0000-000000000003', order_completed, product_post, 'Post-Event Magazine', 1, 30000.00, 30000.00, '[]', 0, now(), NULL),
        ('31000000-0000-0000-0000-000000000004', order_completed, product_travel, 'Travel Book', 1, 55000.00, 55000.00, '[]', 1, now(), NULL)
    ON CONFLICT ("Id") DO UPDATE SET
        "OrderId" = EXCLUDED."OrderId",
        "ProductId" = EXCLUDED."ProductId",
        "ProductName" = EXCLUDED."ProductName",
        "Quantity" = EXCLUDED."Quantity",
        "UnitPrice" = EXCLUDED."UnitPrice",
        "LineTotal" = EXCLUDED."LineTotal",
        "UpdatedAt" = now();

    INSERT INTO "Payments"
        ("Id", "OrderId", "Reference", "Amount", "Status", "Purpose", "ProviderPayload", "CreatedAt", "UpdatedAt")
    VALUES
        ('32000000-0000-0000-0000-000000000001', order_deposit, 'TEST-DEPOSIT-0001', 37500.00, 1, 0, '{"provider":"sample","test":true}', now(), NULL),
        ('32000000-0000-0000-0000-000000000002', order_completed, 'TEST-DEPOSIT-0002', 38250.00, 1, 0, '{"provider":"sample","test":true}', now() - interval '14 days', NULL),
        ('32000000-0000-0000-0000-000000000003', order_completed, 'TEST-BALANCE-0002', 38250.00, 1, 1, '{"provider":"sample","test":true}', now() - interval '7 days', NULL)
    ON CONFLICT ("Id") DO UPDATE SET
        "OrderId" = EXCLUDED."OrderId",
        "Reference" = EXCLUDED."Reference",
        "Amount" = EXCLUDED."Amount",
        "Status" = EXCLUDED."Status",
        "Purpose" = EXCLUDED."Purpose",
        "ProviderPayload" = EXCLUDED."ProviderPayload",
        "UpdatedAt" = now();

    INSERT INTO "Photos"
        ("Id", "EventId", "UploaderId", "FileUrl", "FileName", "Width", "Height",
         "GuestUploaded", "Status", "RejectionReason", "CreatedAt", "UpdatedAt")
    VALUES
        ('50000000-0000-0000-0000-000000000001', event_wedding, owner_id,
         'https://example.com/sample/wedding-portrait.jpg', 'wedding-portrait.jpg', 3000, 4000, false, 1, NULL, now(), NULL),
        ('50000000-0000-0000-0000-000000000002', event_wedding, owner_id,
         'https://example.com/sample/guest-dance.jpg', 'guest-dance.jpg', 2400, 3200, true, 0, NULL, now(), NULL),
        ('50000000-0000-0000-0000-000000000003', event_birthday, owner_id,
         'https://example.com/sample/low-resolution.jpg', 'low-resolution.jpg', 800, 600, true, 2,
         'Image resolution is too small for print.', now(), NULL)
    ON CONFLICT ("Id") DO UPDATE SET
        "EventId" = EXCLUDED."EventId",
        "UploaderId" = EXCLUDED."UploaderId",
        "FileUrl" = EXCLUDED."FileUrl",
        "FileName" = EXCLUDED."FileName",
        "Width" = EXCLUDED."Width",
        "Height" = EXCLUDED."Height",
        "GuestUploaded" = EXCLUDED."GuestUploaded",
        "Status" = EXCLUDED."Status",
        "RejectionReason" = EXCLUDED."RejectionReason",
        "UpdatedAt" = now();

    INSERT INTO "Proofs"
        ("Id", "OrderId", "OrderItemId", "RevisionNumber", "FileUrl", "GeneralComment", "Status", "DesignerId", "CreatedAt", "UpdatedAt")
    VALUES
        ('60000000-0000-0000-0000-000000000001', order_deposit, '31000000-0000-0000-0000-000000000001', 1,
         'https://example.com/sample/wedding-proof-v1.pdf', 'Please check the cover photo and names.', 0, designer_id, now(), NULL),
        ('60000000-0000-0000-0000-000000000002', order_completed, '31000000-0000-0000-0000-000000000003', 1,
         'https://example.com/sample/birthday-proof-approved.pdf', 'Approved for production.', 1, designer_id, now() - interval '8 days', NULL)
    ON CONFLICT ("Id") DO UPDATE SET
        "OrderId" = EXCLUDED."OrderId",
        "RevisionNumber" = EXCLUDED."RevisionNumber",
        "FileUrl" = EXCLUDED."FileUrl",
        "GeneralComment" = EXCLUDED."GeneralComment",
        "Status" = EXCLUDED."Status",
        "DesignerId" = EXCLUDED."DesignerId",
        "UpdatedAt" = now();

    INSERT INTO "PrintFiles"
        ("Id", "OrderId", "FileUrl", "Status", "ValidationResult", "CreatedAt", "UpdatedAt")
    VALUES
        ('70000000-0000-0000-0000-000000000001', order_completed,
         'https://example.com/sample/birthday-print-ready.pdf', 1,
         'Sample record only; no PDF file is generated by this seed.', now() - interval '7 days', NULL)
    ON CONFLICT ("Id") DO UPDATE SET
        "OrderId" = EXCLUDED."OrderId",
        "FileUrl" = EXCLUDED."FileUrl",
        "Status" = EXCLUDED."Status",
        "ValidationResult" = EXCLUDED."ValidationResult",
        "UpdatedAt" = now();

    INSERT INTO "TravelBooks"
        ("Id", "OrderId", "Title", "TemplateName", "CreatedAt", "UpdatedAt")
    VALUES
        (book_id, order_completed, 'Maya’s Celebration Trip', 'Classic', now(), NULL)
    ON CONFLICT ("Id") DO UPDATE SET
        "OrderId" = EXCLUDED."OrderId",
        "Title" = EXCLUDED."Title",
        "TemplateName" = EXCLUDED."TemplateName",
        "UpdatedAt" = now();

    INSERT INTO "TravelBookPages"
        ("Id", "TravelBookId", "PageNumber", "LayoutJson", "CreatedAt", "UpdatedAt")
    VALUES
        ('41000000-0000-0000-0000-000000000001', book_id, 1,
         '{"background":"#f5efe6","elements":[{"type":"text","text":"Our Celebration","x":40,"y":50}]}', now(), NULL),
        ('41000000-0000-0000-0000-000000000002', book_id, 2,
         '{"background":"#ffffff","elements":[{"type":"image","src":"https://example.com/sample/trip-photo.jpg","x":20,"y":20,"width":80,"height":60}]}', now(), NULL)
    ON CONFLICT ("Id") DO UPDATE SET
        "TravelBookId" = EXCLUDED."TravelBookId",
        "PageNumber" = EXCLUDED."PageNumber",
        "LayoutJson" = EXCLUDED."LayoutJson",
        "UpdatedAt" = now();
END $$;

COMMIT;

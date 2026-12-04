# Database migrations

These scripts upgrade an existing database. They are separate from the fresh-install bootstrap in `database/run-db.bat`.

## Current release order

For a database that already has the prior Re:Market schema, back it up and apply these scripts to the intended database in this order:

1. `202611_khieu_nai_tai_khoan.sql` — account appeal tables/columns and account-lock counters. Also adds review-response and dispute-response columns when missing.
2. `202611_danh_gia_phan_hoi_shop.sql` — standalone compatibility migration for review-response columns; it is idempotent and becomes a no-op after step 1.
3. `202611_seed_tukhoacam_high_low.sql` — synchronizes moderation keyword levels. Requires the prior moderation schema to already include `dbo.TuKhoaCam.MucDo` and `dbo.fn_ChuanHoaChuoi`.
4. `202611_payment_refund_due.sql` — adds the refund-due states and updates order-state procedures.
5. `20261203_product_quantity.sql` — adds inventory quantity columns to products, cart rows, and order lines when missing. This fixes runtime queries that require `dbo.SanPham.SoLuong` without recreating the database.
6. `20261204_admin_cancel_delivered_refund.sql` — allows Admin to cancel `DELIVERED` / `COMPLETED` orders (for `REFUND_BUYER` dispute resolution and refund flows) while keeping buyer/seller direct cancellations blocked.
7. `20261204_shipping_tracking_and_payout.sql` — adds carrier/tracking fields and payout workflow tables.
8. `20261204_per_shop_shipping_fees.sql` — stores the buyer's preferred carrier, calculates a carrier-and-area estimate per seller order, and updates the cart/buy-now procedures. Requires step 7.
9. `202611_cauhinh_ai_mo_rong.sql` — adds seller-assistant and moderation settings to `dbo.CauHinhAI`.
10. `202612_smart_meetup_coordinates.sql` — adds validated latitude/longitude columns to `dbo.DonHangGapTrucTiep`.

Most scripts use the database selected by the connection. Shipping steps 7–8 explicitly switch to the project's default `SecondHandMarketplace` database so they remain safe when launched from SSMS with `master` selected. If the web app uses a custom database name, change the `USE` line in those two scripts to that database before running. Stop if the migration assumptions do not match the actual schema; do not run the fresh-install bootstrap against a database with data.

## Application database permissions

Run these schema changes using a separate deployment/migration identity. The web application's SQL identity should have only the reads, writes, and stored-procedure execution its features need; it should not have broad permission to create/alter tables, constraints, or procedures. The application has a few narrow, idempotent compatibility checks at startup, but production databases should be upgraded with the reviewed migration scripts above.

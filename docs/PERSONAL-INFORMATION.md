# What is stored about a person, and why

Every column that says something about somebody is on the first list, with the law that asks for it, quoted, or the job that cannot be done without it. One with neither is not stored. Every other column is on the second list: it says nothing about anybody by itself. `PersonalInformationTests` reads every column of every table, and every field inside a json column, and fails on one that is on neither list, whatever it is called. No list of words is used to guess: a condition, a reason or what somebody said is called nothing in particular.

A derived project owns this file and fills both lists with its own (`docs/runbooks/merging-personal-information.md`). The rows below are the template's and its sample's.

## What says something about somebody

| Stored | The law, or the job |
|---|---|
| `public.customers.name` `public.customers.email` | The sample's customer is somebody to send an order to |
| `public.customers.is_active` | Whether they are still a customer. The sample shows it and no rule reads it; a project would drop it |
| `public.orders.status` `public.orders.order_date` `public.order_items.product_name` `public.order_items.quantity` | What a customer ordered and when, and whether it has gone to them |
| `public.customers.owner_subject` `public.customers.last_updated_by` `public.orders.owner_subject` `public.products.owner_subject` `public.idempotency_records.owner_subject` `public.tenant_settings.updated_by` | The id somebody signs in under. A record is shown to whoever made it, and a change is done once for them. A form that is open says whether its reader made the last change |
| `public.outbox_messages.payload` `public.outbox_messages.error` | What happened, for those who act on it: here an order, by the ids of the order, its customer and whoever made it, with its status and totals. Why a message was not sent, which is free words. Both go thirty days after the message was sent or given up (`OutboxProcessor:RetentionDays`) |
| `public.job_runs.summary` | What a nightly job did, in its own words: by count, never by name |
| `public.browser_sessions.value` | Who is signed in, encrypted. A signed-in browser holds no token, so the server has to |

## Columns that say nothing about anybody

The key of a row and of the row it belongs to, when it was written, prices and names of things, and what the software keeps for itself.

| Table | Columns |
|---|---|
| `public.browser_sessions` | `id` `expiresattime` `slidingexpirationinseconds` `absoluteexpiration` |
| `public.customers` | `id` `tenant_id` `date_created` `last_updated` |
| `public.idempotency_records` | `tenant_id` `operation` `idempotency_key` `request_hash` `resource_id` `created_on_utc` |
| `public.inbox_messages` | `consumer` `message_id` `processed_on_utc` |
| `public.job_runs` | `id` `job_name` `started_on_utc` `completed_on_utc` `outcome` |
| `public.order_items` | `id` `order_id` `product_id` `unit_price_excluding_gst` `currency` `gst_rate` `tenant_id` |
| `public.orders` | `id` `customer_id` `tenant_id` `date_created` `last_updated` |
| `public.outbox_messages` | `id` `occurred_on_utc` `type` `correlation_id` `processed_on_utc` `retry_count` `processing_id` `locked_until_utc` `replay_count` `replayed_on_utc` `errored_on_utc` |
| `public.products` | `id` `name` `description` `price_amount` `price_currency` `stock` `tenant_id` `date_created` `last_updated` |
| `public.schemaversions` | `schemaversionsid` `scriptname` `applied` |
| `public.tenant_settings` | `tenant_id` `palette` `date_created` `last_updated` |
| `public.watched_jobs` | `job_name` `watched_since_utc` |

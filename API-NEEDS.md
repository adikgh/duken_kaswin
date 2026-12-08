# Windows касса (kassa-win) үшін сервер API: не керек

2026-12-09. `duken/API.md`-ге жауап. Барлығы `api/sync/` ішінде, `POST`, JSON, `X-Device-Token`.
Бар форматты бұзбаймыз (poswin), жаңасы — жаңа файл не жаңа өріс, `SYNC_API_VER = 3`.
Касса өз SQLite схемасын ұстайды, MySQL кестелерін көшірмейді.

## Басымдық [1]: онсыз касса жұмыс істемейді

### 1. `catalog.php` (pull орнына, жеңіл)
Сұрау: `{ "since": "2026-12-09 10:00:00" | null }`. `since` жоқ болса, бәрі.
Жауап:
```json
{ "ok": true, "time": "Y-m-d H:i:s",
  "company": { "id": 1, "name": "...", "bin": null, "phone": null, "address": null },
  "branch": { "id": 1, "name": "...", "pay_types": "...", "pay_default": "..." },
  "receipt": { ...company_receipt.cfg + точканың receipt_cfg біріктірілген... },
  "catalogs": [ { "id", "parent_id", "name", "number", "color", "arh" } ],
  "products": [ { "id", "catalog_id", "name_kz", "name_ru", "price", "cost_price", "unit", "article",
                  "change_price", "sale", "arh", "number", "img", "upd_dt" } ],
  "barcodes": [ { "barcode", "product_id" } ],
  "barcodes_full": true,
  "promos": [ ...company_promo... ] }
```
- `since` болса: тек `upd_dt >= since` тауарлар (өшірілгені `arh = 1` болып келеді).
- Штрихкодтар: `since` болса, өзгерген тауарлардың **барлық** штрихкоды (касса сол тауарлардың штрихкодын ауыстырады).
- `price` int ретінде (қазір varchar).

### 2. `staff.php`
Жауап: `{ "ok": true, "staff": [ { "id", "user_id", "name", "surname", "position_id", "position", "archive", "pin_hash", "perm": { "discount": 1, "price": 1, "delete": 1, "return": 1, "cash_out": 1, "z_report": 1 } } ] }`
- `pin_hash = sha256(device_salt + ":" + code)` hex. `device_salt` = құрылғыға тән (мысалы `company_device.token`-нің алғашқы 16 таңбасы емес, бөлек `company_device.salt`), касса оны login жауабынан біледі.
- `pull.php` ашық `company_staff.code` жіберуін тоқтату (poswin үшін ескі өріс қалса, ең болмаса жаңа кассаға керек емес).
- `perm`: әзірге лауазымнан (`company_staff_positions`), бәрі 1 болса да жарайды, касса өрісті қазірден оқиды.

### 3. `stock.php`
Сұрау: `{ "since": ... | null }`. Жауап: `{ "ok": true, "time", "stock": [ { "product_id", "qty" } ] }` — точканың складтары (`stock_warehouse.branch_id`) бойынша жиынтық. Касса тек ескерту үшін қолданады, жергілікті сатуды өзі азайтады.

### 4. `push.php` кеңейту
Бар `orders`, `shifts` сол күйі. Қосылатыны:
```json
{ "orders": [ { "uuid", "order": {...retail_orders...}, "products": [ { "uuid": "...", "product_id", "quantity", "price", "weight" } ], "log": [] } ],
  "shifts": [ ... ],
  "shift_cash": [ { "uuid", "shift_uuid", "type": "in|out", "category", "amount", "comment", "user_id", "ins_dt" } ],
  "returns": [ { "uuid", "order_uuid", "shift_uuid", "method": "cash|qr|transfer|debt", "reason", "user_id", "ins_dt",
                 "items": [ { "order_product_uuid", "product_id", "qty", "price" } ] } ],
  "debt_pays": [ { "uuid", "order_uuid", "client_phone", "amount", "method", "user_id", "shift_uuid", "ins_dt" } ] }
```
Жауап: `{ "ok": true, "orders": {uuid: id}, "shifts": {...}, "shift_cash": {...}, "returns": {...}, "debt_pays": {...}, "nums": {...}, "errors": [ {uuid, error} ] }`.
- Тауар жолы `uuid` бойынша жаңартылады (өшірілмейді) → қайтару сілтемесі үзілмейді.
- `returns`: сервер `rtn::create` шақырады. `order_uuid` серверде әлі жоқ болса → `errors: wait_order`, касса келесі жолы қайта жібереді (касса заказды бірінші жібереді).
- `shift_uuid` арқылы `shift_id` серверде табылады; смена әлі жоқ болса, жолды сақтап, смена келгенде байлау (не `wait_shift`).
- Склад: push келген әр заказдың өз күні бойынша reconcile (3 күндік шек емес).
- Смена: `number` мен `z_number` сервер береді, жауапта қайтарсын (касса Z-есепке жазады): `"shift_nums": {uuid: {"number", "z_number"}}`.

## Басымдық [2]

- `client.php` — `{ "phone" }` → `{ "client": { "id", "name", "phone", "cashback", "debt" } | null }`. Онлайн ғана.
- `order.php` — `{ "number", "date" }` не `{ "uuid" }` → заказ тауарларымен (`uuid`-тарымен), ескі заказды қайтару үшін.
- Кэшбэк: офлайн заказ push болғанда сервер есептейді (касса есептемейді), `client.php` балансын көрсетеді.

## Касса не жібереді (ақпарат)

- Төлем: `pay_cash`, `pay_qr` (Kaspi QR), `pay_transfer` (карта/терминал), `debt_sum`, `payment_method` = негізгі әдіс (`cash|qr|transfer|mixed|debt`). Веб касса аралас төлемде осы форматты ұстасын.
- Салмақты тауар: `quantity = 1`, `weight = кг`, `price = жол сомасы` (веб кассадағыдай).
- Даналы тауар: `quantity` int (бөлшек саны салмақтыдан басқаға рұқсат жоқ).
- Уақыт: жергілікті `Y-m-d H:i:s` (касса уақыты +05:00 деп есептеледі).

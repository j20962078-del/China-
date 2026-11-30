-- China Fishing — этап 5 (и 6): магазин, товары, снасти, приманки и прикормки.
-- Выполнить ОДИН раз: Supabase → SQL Editor → New query → вставить всё → Run.
-- Нужны выполненные 01–07.
-- Каталог товаров загрузит сама игра при первом входе владельца (см. инструкцию).

create table if not exists public.shop_items (
  id           text primary key check (id ~ '^[a-z0-9_]{2,60}$'),
  name         text not null check (char_length(name) between 1 and 80),
  description  text not null default '',
  stat_text    text not null default '',
  category     text not null check (category in ('Удочки','Фидерные','Карповые','Пикерные','Спиннинговые','Поплавочные','Маркерные',
                 'Катушки','Лески','Крючки','Поплавки','Грузила','Оснастки','Наживки','Приманки','Прикормки','Материалы','Прочее')),
  sub          text,
  maker        text,
  price        int  not null default 0 check (price between 0 and 2000000000),
  price_gold   int  not null default 0 check (price_gold between 0 and 2000000000),
  sale_price   int  check (sale_price between 0 and 2000000000),            -- NULL — без акции
  power        real not null default 0,
  stat2        real not null default 0,
  consumable   boolean not null default false,
  pack_size    int  not null default 1 check (pack_size between 1 and 1000),
  min_level    int  not null default 1 check (min_level between 1 and 99),
  color        text not null default '#808080' check (color ~ '^#[0-9a-fA-F]{6}$'),
  family       text,
  compat       text,
  targets      text[] not null default '{}',
  model        text,
  length       real not null default 0,
  special      boolean not null default false,
  enabled      boolean not null default true,
  is_custom    boolean not null default false,
  updated_at   timestamptz not null default now()
);
create index if not exists shop_items_cat on public.shop_items (category);

alter table public.shop_items enable row level security;
revoke all on public.shop_items from anon, authenticated;

-- ---------- Права ----------
update public.admin_roles r set permissions = (
  select array(select distinct x from unnest(r.permissions || v.perms) as x)
) from (values
  ('main_admin',      array['shop.view','shop.edit','shop.import']),
  ('admin',           array['shop.view','shop.edit']),
  ('content_manager', array['shop.view','shop.edit']),
  ('economy_manager', array['shop.view'])
) as v(role, perms) where r.role = v.role;

-- =====================================================================
-- ДЛЯ ИГРЫ
-- =====================================================================
-- Каталог: не секретный, доступен и до входа
create or replace function public.game_shop_catalog() returns jsonb
language sql security definer set search_path = public stable as $$
  select jsonb_build_object('items', coalesce((select jsonb_agg(jsonb_build_object(
      'id', i.id, 'name', i.name, 'desc', i.description, 'stat_text', i.stat_text, 'category', i.category,
      'sub', coalesce(i.sub,''), 'maker', coalesce(i.maker,''), 'price', i.price, 'price_gold', i.price_gold,
      'sale_price', coalesce(i.sale_price, -1), 'power', i.power, 'stat2', i.stat2, 'consumable', i.consumable,
      'pack_size', i.pack_size, 'min_level', i.min_level, 'color', i.color, 'family', coalesce(i.family,''),
      'compat', coalesce(i.compat,''), 'targets', to_jsonb(i.targets), 'model', coalesce(i.model,''),
      'length', i.length, 'special', i.special, 'enabled', i.enabled, 'custom', i.is_custom) order by i.id)
      from public.shop_items i), '[]'::jsonb));
$$;

-- Нужна ли загрузка каталога из игры (только для аккаунтов с правом shop.import и пока таблица пуста)
create or replace function public.shop_import_needed() returns boolean
language sql security definer set search_path = public stable as $$
  select public.has_perm('shop.import') and not exists (select 1 from public.shop_items);
$$;

-- Первичная загрузка каталога из игры (один раз, пока таблица пуста)
create or replace function public.admin_shop_import(p_items jsonb) returns int
language plpgsql security definer set search_path = public as $$
declare n int;
begin
  if not public.has_perm('shop.import') then raise exception 'forbidden'; end if;
  if exists (select 1 from public.shop_items) then raise exception 'already_imported'; end if;
  if jsonb_typeof(p_items) <> 'array' or jsonb_array_length(p_items) = 0 or jsonb_array_length(p_items) > 2000 then raise exception 'bad_list'; end if;
  insert into public.shop_items (id, name, description, stat_text, category, sub, maker, price, price_gold, sale_price, power, stat2,
      consumable, pack_size, min_level, color, family, compat, targets, model, length, special)
  select x.id, x.name, coalesce(x.desc,''), coalesce(x.stat_text,''), x.category, nullif(x.sub,''), nullif(x.maker,''),
         coalesce(x.price,0), coalesce(x.price_gold,0), case when coalesce(x.sale_price,-1) < 0 then null else x.sale_price end,
         coalesce(x.power,0), coalesce(x.stat2,0), coalesce(x.consumable,false), greatest(coalesce(x.pack_size,1),1),
         least(greatest(coalesce(x.min_level,1),1),99), coalesce(nullif(x.color,''),'#808080'), nullif(x.family,''), nullif(x.compat,''),
         coalesce(x.targets,'{}'), nullif(x.model,''), coalesce(x.length,0), coalesce(x.special,false)
  from jsonb_to_recordset(p_items) as x(id text, name text, "desc" text, stat_text text, category text, sub text, maker text,
      price int, price_gold int, sale_price int, power real, stat2 real, consumable boolean, pack_size int, min_level int,
      color text, family text, compat text, targets text[], model text, length real, special boolean);
  get diagnostics n = row_count;
  perform public.audit_write('shop.import', 'shop', 'all', null, jsonb_build_object('items', n), 'первичная загрузка каталога из игры');
  return n;
end $$;

-- =====================================================================
-- ДЛЯ ПАНЕЛИ
-- =====================================================================
create or replace function public.admin_shop_list() returns jsonb
language plpgsql security definer set search_path = public as $$
begin
  if not public.has_perm('shop.view') then raise exception 'forbidden'; end if;
  return coalesce((select jsonb_agg(to_jsonb(i) order by i.category, i.sub nulls first, i.price, i.id) from public.shop_items i), '[]'::jsonb);
end $$;

-- p_data: поля товара (jsonb). Цены меняют только с правом economy.prices, остальное — с shop.edit.
create or replace function public.admin_shop_save(p_id text, p_data jsonb, p_reason text) returns void
language plpgsql security definer set search_path = public as $$
declare o public.shop_items; n public.shop_items; is_new boolean; price_changed boolean := false; other_changed boolean := false; t text;
begin
  if not public.has_perm('shop.edit') and not public.has_perm('economy.prices') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  if p_id !~ '^[a-z0-9_]{2,60}$' then raise exception 'bad_item_id'; end if;
  select * into o from public.shop_items where id = p_id;
  is_new := o.id is null;
  if is_new and not public.has_perm('shop.edit') then raise exception 'forbidden'; end if;

  n.id := p_id;
  n.name        := coalesce(nullif(trim(p_data->>'name'),''), o.name);
  n.description := coalesce(p_data->>'description', o.description, '');
  n.stat_text   := coalesce(p_data->>'stat_text', o.stat_text, '');
  n.category    := coalesce(nullif(p_data->>'category',''), o.category);
  n.sub         := case when p_data ? 'sub' then nullif(p_data->>'sub','') else o.sub end;
  n.maker       := case when p_data ? 'maker' then nullif(p_data->>'maker','') else o.maker end;
  n.price       := coalesce((p_data->>'price')::int, o.price, 0);
  n.price_gold  := coalesce((p_data->>'price_gold')::int, o.price_gold, 0);
  n.sale_price  := case when p_data ? 'sale_price' then (p_data->>'sale_price')::int else o.sale_price end;
  n.power       := coalesce((p_data->>'power')::real, o.power, 0);
  n.stat2       := coalesce((p_data->>'stat2')::real, o.stat2, 0);
  n.consumable  := coalesce((p_data->>'consumable')::boolean, o.consumable, false);
  n.pack_size   := coalesce((p_data->>'pack_size')::int, o.pack_size, 1);
  n.min_level   := coalesce((p_data->>'min_level')::int, o.min_level, 1);
  n.color       := coalesce(nullif(p_data->>'color',''), o.color, '#808080');
  n.special     := coalesce((p_data->>'special')::boolean, o.special, false);
  n.family      := case when p_data ? 'family' then nullif(p_data->>'family','') else o.family end;
  n.compat      := o.compat; n.model := o.model; n.length := coalesce(o.length,0);
  if p_data ? 'targets' then
    n.targets := coalesce(array(select distinct trim(x) from jsonb_array_elements_text(p_data->'targets') x where trim(x) <> ''), '{}');
  else
    n.targets := coalesce(o.targets, '{}');
  end if;
  if n.name is null or n.category is null then raise exception 'item_fields_required'; end if;
  foreach t in array n.targets loop
    if t !~ '^[a-z0-9_]{2,40}$' then raise exception 'bad_fish_id'; end if;
  end loop;
  if n.sale_price is not null and n.sale_price >= n.price and n.price > 0 then raise exception 'bad_sale'; end if;

  if not is_new then
    price_changed := (n.price, n.price_gold, n.sale_price) is distinct from (o.price, o.price_gold, o.sale_price);
    other_changed := (n.name, n.description, n.stat_text, n.category, n.sub, n.maker, n.power, n.stat2, n.consumable, n.pack_size,
                      n.min_level, n.color, n.special, n.family, n.targets)
                     is distinct from
                     (o.name, o.description, o.stat_text, o.category, o.sub, o.maker, o.power, o.stat2, o.consumable, o.pack_size,
                      o.min_level, o.color, o.special, o.family, o.targets);
    if price_changed and not public.has_perm('economy.prices') then raise exception 'forbidden_prices'; end if;
    if other_changed and not public.has_perm('shop.edit') then raise exception 'forbidden'; end if;
    if not price_changed and not other_changed then raise exception 'nothing_changed'; end if;
  end if;

  insert into public.shop_items (id, name, description, stat_text, category, sub, maker, price, price_gold, sale_price, power, stat2,
      consumable, pack_size, min_level, color, family, compat, targets, model, length, special, is_custom)
    values (n.id, n.name, n.description, n.stat_text, n.category, n.sub, n.maker, n.price, n.price_gold, n.sale_price, n.power, n.stat2,
      n.consumable, n.pack_size, n.min_level, n.color, n.family, n.compat, n.targets, n.model, n.length, n.special, true)
  on conflict (id) do update set name = excluded.name, description = excluded.description, stat_text = excluded.stat_text,
      category = excluded.category, sub = excluded.sub, maker = excluded.maker, price = excluded.price, price_gold = excluded.price_gold,
      sale_price = excluded.sale_price, power = excluded.power, stat2 = excluded.stat2, consumable = excluded.consumable,
      pack_size = excluded.pack_size, min_level = excluded.min_level, color = excluded.color, family = excluded.family,
      targets = excluded.targets, special = excluded.special, updated_at = now();

  if is_new then
    perform public.audit_write('shop.create', 'shop', p_id, null, to_jsonb(n) - 'updated_at', p_reason);
  else
    if price_changed then
      perform public.audit_write('shop.price', 'shop', p_id,
        jsonb_build_object('price', o.price, 'price_gold', o.price_gold, 'sale_price', o.sale_price),
        jsonb_build_object('price', n.price, 'price_gold', n.price_gold, 'sale_price', n.sale_price), p_reason);
    end if;
    if other_changed then
      perform public.audit_write('shop.save', 'shop', p_id, to_jsonb(o) - 'updated_at' - 'price' - 'price_gold' - 'sale_price',
        to_jsonb(n) - 'updated_at' - 'price' - 'price_gold' - 'sale_price', p_reason);
    end if;
  end if;
end $$;

create or replace function public.admin_shop_set_enabled(p_id text, p_enabled boolean, p_reason text) returns void
language plpgsql security definer set search_path = public as $$
declare o public.shop_items;
begin
  if not public.has_perm('shop.edit') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  select * into o from public.shop_items where id = p_id;
  if o.id is null then raise exception 'item_not_found'; end if;
  update public.shop_items set enabled = p_enabled, updated_at = now() where id = p_id;
  perform public.audit_write('shop.enabled', 'shop', p_id, jsonb_build_object('enabled', o.enabled), jsonb_build_object('enabled', p_enabled), p_reason);
end $$;

-- Удалять можно только товары, добавленные из панели; товары из игры — скрывать
create or replace function public.admin_shop_delete(p_id text, p_reason text) returns void
language plpgsql security definer set search_path = public as $$
declare o public.shop_items;
begin
  if not public.has_perm('shop.edit') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  select * into o from public.shop_items where id = p_id;
  if o.id is null then raise exception 'item_not_found'; end if;
  if not o.is_custom then raise exception 'item_builtin'; end if;
  delete from public.shop_items where id = p_id;
  perform public.audit_write('shop.delete', 'shop', p_id, to_jsonb(o) - 'updated_at', null, p_reason);
end $$;

-- Массовое изменение цен в серебре на процент (p_category = NULL — все товары). Золото не трогается.
create or replace function public.admin_shop_price_bulk(p_category text, p_percent numeric, p_reason text) returns int
language plpgsql security definer set search_path = public as $$
declare r public.shop_items; np int; ns int; n int := 0;
begin
  if not public.has_perm('economy.prices') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  if p_percent is null or p_percent = 0 or p_percent < -90 or p_percent > 1000 then raise exception 'bad_percent'; end if;
  for r in select * from public.shop_items where (p_category is null or category = p_category) and price > 0 for update loop
    np := greatest(1, round(r.price * (1 + p_percent / 100)));
    ns := case when r.sale_price is null then null else least(greatest(0, round(r.sale_price * (1 + p_percent / 100))), np - 1) end;
    update public.shop_items set price = np, sale_price = ns, updated_at = now() where id = r.id;
    perform public.audit_write('shop.price', 'shop', r.id,
      jsonb_build_object('price', r.price, 'price_gold', r.price_gold, 'sale_price', r.sale_price),
      jsonb_build_object('price', np, 'price_gold', r.price_gold, 'sale_price', ns), p_reason || ' (' || p_percent || '%)');
    n := n + 1;
  end loop;
  return n;
end $$;

create or replace function public.admin_shop_history(p_id text) returns jsonb
language plpgsql security definer set search_path = public as $$
begin
  if not public.has_perm('shop.view') then raise exception 'forbidden'; end if;
  return coalesce((select jsonb_agg(row_to_json(t)) from (
    select created_at, admin_email, action, old_value, new_value, reason
    from public.audit_log where object_type = 'shop' and object_id = p_id order by id desc limit 50) t), '[]'::jsonb);
end $$;

-- ---------- Права на вызов ----------
revoke execute on function public.game_shop_catalog(), public.shop_import_needed(), public.admin_shop_import(jsonb),
  public.admin_shop_list(), public.admin_shop_save(text,jsonb,text), public.admin_shop_set_enabled(text,boolean,text),
  public.admin_shop_delete(text,text), public.admin_shop_price_bulk(text,numeric,text), public.admin_shop_history(text)
  from public, anon, authenticated;
grant execute on function public.game_shop_catalog() to anon, authenticated;
grant execute on function public.shop_import_needed(), public.admin_shop_import(jsonb),
  public.admin_shop_list(), public.admin_shop_save(text,jsonb,text), public.admin_shop_set_enabled(text,boolean,text),
  public.admin_shop_delete(text,text), public.admin_shop_price_bulk(text,numeric,text), public.admin_shop_history(text)
  to authenticated;

insert into public.schema_migrations (version) values ('08_shop') on conflict do nothing;

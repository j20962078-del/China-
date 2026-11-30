-- China Fishing — этап 4: каталог рыб и экономика.
-- Выполнить ОДИН раз: Supabase → SQL Editor → New query → вставить всё → Run.
-- Нужны выполненные 01–06.

-- ---------- Каталог рыб ----------
create table if not exists public.fish (
  id           text primary key check (id ~ '^[a-z0-9_]{2,30}$'),
  name         text not null check (char_length(name) between 1 and 60),
  description  text not null default '',
  habitat      text not null default '',
  min_weight   real not null check (min_weight > 0),
  max_weight   real not null,
  min_length   real not null check (min_length > 0),
  max_length   real not null,
  rarity       int  not null check (rarity between 0 and 3),   -- 0 Обычная, 1 Необычная, 2 Редкая, 3 Легендарная
  resistance   real not null check (resistance between 0.05 and 5),
  aggression   real not null check (aggression between 0 and 3),
  depth_min    real not null check (depth_min >= 0),
  depth_max    real not null,
  baits        text[] not null default '{}',
  price_per_kg int  not null check (price_per_kg between 1 and 1000000),
  price_mult   numeric not null default 1 check (price_mult between 0.01 and 100),
  xp           int  not null check (xp between 0 and 100000),
  spawn_weight real not null check (spawn_weight between 0 and 1000),
  enabled      boolean not null default true,
  is_custom    boolean not null default false,               -- добавлена из панели, а не из игры
  updated_at   timestamptz not null default now(),
  check (max_weight >= min_weight), check (max_length >= min_length), check (depth_max >= depth_min)
);

-- Глобальные настройки экономики (одна строка)
create table if not exists public.economy_settings (
  id               int primary key check (id = 1),
  global_price_mult numeric not null default 1 check (global_price_mult between 0.01 and 100),
  updated_at       timestamptz not null default now()
);
insert into public.economy_settings (id) values (1) on conflict do nothing;

alter table public.fish             enable row level security;
alter table public.economy_settings enable row level security;
revoke all on public.fish, public.economy_settings from anon, authenticated;

-- ---------- Перенос текущих рыб из игры (11 видов); дальше правятся только в панели ----------
insert into public.fish (id, name, description, habitat, min_weight, max_weight, min_length, max_length, rarity,
                         resistance, aggression, depth_min, depth_max, baits, price_per_kg, xp, spawn_weight) values
  ('white_amur', 'Белый амур', 'Крупная растительноядная рыба. Любит прибрежные заросли камыша и мелководье.', 'Заросли камыша, мелководье', 1.5, 18, 40, 110, 1, 1.0, 0.5, 1, 4, array['corn', 'dough', 'lure_spinner_s'], 90, 30, 7),
  ('black_amur', 'Чёрный амур', 'Мощная рыба с тёмной чешуёй. Питается моллюсками, держится у дна.', 'Глубина у дна, ямы', 2, 25, 50, 120, 2, 1.4, 0.7, 3, 7, array['worm', 'corn', 'lure_jig'], 130, 55, 4),
  ('beluga', 'Белуга', 'Легендарный гигант. Встречается крайне редко и сражается до конца.', 'Самые глубокие ямы', 30, 150, 150, 300, 3, 2.0, 0.9, 7, 12, array['fish_piece', 'lure_big'], 420, 400, 0.4),
  ('sturgeon', 'Осётр', 'Древняя рыба с костными пластинами на спине. Ищет пищу на дне.', 'Дно глубоких участков', 5, 60, 80, 200, 3, 1.8, 0.7, 6, 11, array['worm', 'fish_piece'], 300, 220, 0.8),
  ('pike', 'Щука', 'Хищница-засадчица. Бросается на блесну и живца из зарослей.', 'Кромка камыша, кувшинки', 1, 20, 40, 130, 2, 1.2, 1.0, 1, 5, array['lure_spinner', 'lure_wobbler', 'minnow'], 110, 70, 3),
  ('crucian', 'Карась', 'Самая частая добыча. Охотно берёт червя и хлеб, сопротивляется слабо.', 'Мелководье, у кувшинок', 0.1, 2.5, 12, 40, 0, 0.35, 0.3, 0.5, 3, array['worm', 'bread', 'dough', 'corn'], 40, 8, 22),
  ('ruffe', 'Ёрш', 'Колючий мелкий хищник. Клюёт на червя у самого дна.', 'Дно, ближе к берегу', 0.03, 0.35, 6, 18, 0, 0.25, 0.4, 1, 5, array['worm', 'maggot'], 30, 4, 18),
  ('catfish', 'Сом', 'Огромный усатый хищник. Ночной охотник, держится в ямах и под корягами.', 'Глубокие ямы, коряги', 3, 90, 70, 250, 3, 1.9, 0.8, 5, 10, array['worm', 'fish_piece', 'lure_big'], 150, 180, 1),
  ('perch', 'Окунь', 'Полосатый хищник. Стайный, хватает блёсны и червей.', 'Свалы глубины, у мостов', 0.1, 2.5, 15, 45, 0, 0.5, 0.8, 1.5, 6, array['worm', 'maggot', 'lure_spinner_s', 'minnow'], 60, 14, 14),
  ('zander', 'Судак', 'Осторожный хищник с клыкастой пастью. Предпочитает глубину и чистую воду.', 'Глубина, течение у ям', 1, 15, 40, 100, 2, 1.1, 0.8, 4, 9, array['minnow', 'lure_jig', 'lure_wobbler'], 120, 60, 3),
  ('carp', 'Сазан', 'Сильная и хитрая рыба. Лучшая цель для настоящего вываживания.', 'Средние глубины, илистое дно', 1, 30, 30, 100, 1, 1.3, 0.6, 2, 7, array['corn', 'dough', 'boilie', 'worm'], 85, 45, 8)
on conflict (id) do nothing;

-- ---------- Права ----------
update public.admin_roles r set permissions = (
  select array(select distinct x from unnest(r.permissions || v.perms) as x)
) from (values
  ('main_admin',      array['fish.view','fish.edit','economy.prices']),
  ('admin',           array['fish.view','fish.edit']),
  ('content_manager', array['fish.view','fish.edit']),
  ('economy_manager', array['fish.view','economy.prices'])
) as v(role, perms) where r.role = v.role;

-- =====================================================================
-- ДЛЯ ИГРЫ: каталог (не секретный, доступен и до входа). Цена уже с учётом коэффициентов.
-- =====================================================================
create or replace function public.game_fish_catalog() returns jsonb
language sql security definer set search_path = public stable as $$
  select jsonb_build_object(
    'global_mult', (select global_price_mult from public.economy_settings where id = 1),
    'fish', coalesce((select jsonb_agg(jsonb_build_object(
        'id', f.id, 'name', f.name, 'desc', f.description, 'habitat', f.habitat,
        'rarity', f.rarity, 'min_w', f.min_weight, 'max_w', f.max_weight, 'min_l', f.min_length, 'max_l', f.max_length,
        'resistance', f.resistance, 'aggression', f.aggression, 'depth_min', f.depth_min, 'depth_max', f.depth_max,
        'baits', to_jsonb(f.baits),
        'price_per_kg', greatest(1, round(f.price_per_kg * f.price_mult * (select global_price_mult from public.economy_settings where id = 1))::int),
        'xp', f.xp, 'spawn_weight', case when f.enabled then f.spawn_weight else 0 end,
        'enabled', f.enabled, 'custom', f.is_custom) order by f.id) from public.fish f), '[]'::jsonb));
$$;

-- =====================================================================
-- ДЛЯ ПАНЕЛИ
-- =====================================================================
create or replace function public.admin_fish_list() returns jsonb
language plpgsql security definer set search_path = public as $$
declare gm numeric;
begin
  if not public.has_perm('fish.view') then raise exception 'forbidden'; end if;
  select global_price_mult into gm from public.economy_settings where id = 1;
  return jsonb_build_object('global_mult', gm, 'fish', coalesce((select jsonb_agg(to_jsonb(f) ||
      jsonb_build_object('effective_price', greatest(1, round(f.price_per_kg * f.price_mult * gm)::int))
      order by f.rarity, f.id) from public.fish f), '[]'::jsonb));
end $$;

-- p_data: поля рыбы одним объектом (jsonb). Цены меняют только с правом economy.prices.
create or replace function public.admin_fish_save(p_id text, p_data jsonb, p_reason text) returns void
language plpgsql security definer set search_path = public as $$
declare o public.fish; n public.fish; is_new boolean; price_changed boolean := false; other_changed boolean := false; b text;
begin
  if not public.has_perm('fish.edit') and not public.has_perm('economy.prices') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  if p_id !~ '^[a-z0-9_]{2,30}$' then raise exception 'bad_fish_id'; end if;
  select * into o from public.fish where id = p_id;
  is_new := o.id is null;
  if is_new and not public.has_perm('fish.edit') then raise exception 'forbidden'; end if;

  n.id := p_id;
  n.name         := coalesce(nullif(trim(p_data->>'name'),''), o.name);
  n.description  := coalesce(p_data->>'description', o.description, '');
  n.habitat      := coalesce(p_data->>'habitat', o.habitat, '');
  n.min_weight   := coalesce((p_data->>'min_weight')::real, o.min_weight);
  n.max_weight   := coalesce((p_data->>'max_weight')::real, o.max_weight);
  n.min_length   := coalesce((p_data->>'min_length')::real, o.min_length);
  n.max_length   := coalesce((p_data->>'max_length')::real, o.max_length);
  n.rarity       := coalesce((p_data->>'rarity')::int, o.rarity);
  n.resistance   := coalesce((p_data->>'resistance')::real, o.resistance);
  n.aggression   := coalesce((p_data->>'aggression')::real, o.aggression);
  n.depth_min    := coalesce((p_data->>'depth_min')::real, o.depth_min);
  n.depth_max    := coalesce((p_data->>'depth_max')::real, o.depth_max);
  if p_data ? 'baits' then
    n.baits := coalesce(array(select distinct trim(x) from jsonb_array_elements_text(p_data->'baits') x where trim(x) <> ''), '{}');
  else
    n.baits := coalesce(o.baits, '{}');
  end if;
  n.price_per_kg := coalesce((p_data->>'price_per_kg')::int, o.price_per_kg);
  n.price_mult   := coalesce((p_data->>'price_mult')::numeric, o.price_mult, 1);
  n.xp           := coalesce((p_data->>'xp')::int, o.xp);
  n.spawn_weight := coalesce((p_data->>'spawn_weight')::real, o.spawn_weight);

  if n.name is null or n.min_weight is null or n.max_weight is null or n.min_length is null or n.max_length is null
     or n.rarity is null or n.resistance is null or n.aggression is null or n.depth_min is null or n.depth_max is null
     or n.price_per_kg is null or n.xp is null or n.spawn_weight is null then raise exception 'fish_fields_required'; end if;
  foreach b in array n.baits loop
    if b !~ '^[a-z0-9_]{2,40}$' then raise exception 'bad_bait_id'; end if;
  end loop;

  if not is_new then
    price_changed := (n.price_per_kg, n.price_mult) is distinct from (o.price_per_kg, o.price_mult);
    other_changed := (n.name, n.description, n.habitat, n.min_weight, n.max_weight, n.min_length, n.max_length, n.rarity,
                      n.resistance, n.aggression, n.depth_min, n.depth_max, n.baits, n.xp, n.spawn_weight)
                     is distinct from
                     (o.name, o.description, o.habitat, o.min_weight, o.max_weight, o.min_length, o.max_length, o.rarity,
                      o.resistance, o.aggression, o.depth_min, o.depth_max, o.baits, o.xp, o.spawn_weight);
    if price_changed and not public.has_perm('economy.prices') then raise exception 'forbidden_prices'; end if;
    if other_changed and not public.has_perm('fish.edit') then raise exception 'forbidden'; end if;
    if not price_changed and not other_changed then raise exception 'nothing_changed'; end if;
  end if;

  insert into public.fish (id, name, description, habitat, min_weight, max_weight, min_length, max_length, rarity, resistance,
      aggression, depth_min, depth_max, baits, price_per_kg, price_mult, xp, spawn_weight, is_custom)
    values (n.id, n.name, n.description, n.habitat, n.min_weight, n.max_weight, n.min_length, n.max_length, n.rarity, n.resistance,
      n.aggression, n.depth_min, n.depth_max, n.baits, n.price_per_kg, n.price_mult, n.xp, n.spawn_weight, true)
  on conflict (id) do update set name = excluded.name, description = excluded.description, habitat = excluded.habitat,
      min_weight = excluded.min_weight, max_weight = excluded.max_weight, min_length = excluded.min_length,
      max_length = excluded.max_length, rarity = excluded.rarity, resistance = excluded.resistance,
      aggression = excluded.aggression, depth_min = excluded.depth_min, depth_max = excluded.depth_max, baits = excluded.baits,
      price_per_kg = excluded.price_per_kg, price_mult = excluded.price_mult, xp = excluded.xp,
      spawn_weight = excluded.spawn_weight, updated_at = now();

  if is_new then
    perform public.audit_write('fish.create', 'fish', p_id, null, to_jsonb(n) - 'updated_at', p_reason);
  else
    if price_changed then
      perform public.audit_write('fish.price', 'fish', p_id,
        jsonb_build_object('price_per_kg', o.price_per_kg, 'price_mult', o.price_mult),
        jsonb_build_object('price_per_kg', n.price_per_kg, 'price_mult', n.price_mult), p_reason);
    end if;
    if other_changed then
      perform public.audit_write('fish.save', 'fish', p_id, to_jsonb(o) - 'updated_at' - 'price_per_kg' - 'price_mult',
        to_jsonb(n) - 'updated_at' - 'price_per_kg' - 'price_mult', p_reason);
    end if;
  end if;
end $$;

create or replace function public.admin_fish_set_enabled(p_id text, p_enabled boolean, p_reason text) returns void
language plpgsql security definer set search_path = public as $$
declare o public.fish;
begin
  if not public.has_perm('fish.edit') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  select * into o from public.fish where id = p_id;
  if o.id is null then raise exception 'fish_not_found'; end if;
  update public.fish set enabled = p_enabled, updated_at = now() where id = p_id;
  perform public.audit_write('fish.enabled', 'fish', p_id, jsonb_build_object('enabled', o.enabled), jsonb_build_object('enabled', p_enabled), p_reason);
end $$;

-- Удалять можно только рыбу, добавленную из панели; рыбу из игры — отключать
create or replace function public.admin_fish_delete(p_id text, p_reason text) returns void
language plpgsql security definer set search_path = public as $$
declare o public.fish;
begin
  if not public.has_perm('fish.edit') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  select * into o from public.fish where id = p_id;
  if o.id is null then raise exception 'fish_not_found'; end if;
  if not o.is_custom then raise exception 'fish_builtin'; end if;
  delete from public.fish where id = p_id;
  perform public.audit_write('fish.delete', 'fish', p_id, to_jsonb(o) - 'updated_at', null, p_reason);
end $$;

-- Изменить цену группе рыб на процент (p_rarity = NULL — всем). Меняет коэффициент рыбы.
create or replace function public.admin_fish_price_group(p_rarity int, p_percent numeric, p_reason text) returns int
language plpgsql security definer set search_path = public as $$
declare r public.fish; nm numeric; n int := 0;
begin
  if not public.has_perm('economy.prices') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  if p_percent is null or p_percent < -90 or p_percent > 1000 or p_percent = 0 then raise exception 'bad_percent'; end if;
  for r in select * from public.fish where p_rarity is null or rarity = p_rarity for update loop
    nm := round(r.price_mult * (1 + p_percent / 100), 4);
    if nm < 0.01 or nm > 100 then raise exception 'bad_percent'; end if;
    update public.fish set price_mult = nm, updated_at = now() where id = r.id;
    perform public.audit_write('fish.price', 'fish', r.id,
      jsonb_build_object('price_per_kg', r.price_per_kg, 'price_mult', r.price_mult),
      jsonb_build_object('price_per_kg', r.price_per_kg, 'price_mult', nm), p_reason || ' (' || p_percent || '%)');
    n := n + 1;
  end loop;
  return n;
end $$;

create or replace function public.admin_fish_history(p_id text) returns jsonb
language plpgsql security definer set search_path = public as $$
begin
  if not public.has_perm('fish.view') then raise exception 'forbidden'; end if;
  return coalesce((select jsonb_agg(row_to_json(t)) from (
    select created_at, admin_email, action, old_value, new_value, reason
    from public.audit_log where object_type = 'fish' and object_id = p_id order by id desc limit 50) t), '[]'::jsonb);
end $$;

create or replace function public.admin_economy_set(p_mult numeric, p_reason text) returns void
language plpgsql security definer set search_path = public as $$
declare o numeric;
begin
  if not public.has_perm('economy.prices') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  if p_mult is null or p_mult < 0.01 or p_mult > 100 then raise exception 'bad_mult'; end if;
  select global_price_mult into o from public.economy_settings where id = 1;
  update public.economy_settings set global_price_mult = p_mult, updated_at = now() where id = 1;
  perform public.audit_write('economy.global_mult', 'economy', 'global', jsonb_build_object('mult', o), jsonb_build_object('mult', p_mult), p_reason);
end $$;

-- ---------- Права на вызов ----------
revoke execute on function public.game_fish_catalog(), public.admin_fish_list(), public.admin_fish_save(text,jsonb,text),
  public.admin_fish_set_enabled(text,boolean,text), public.admin_fish_delete(text,text),
  public.admin_fish_price_group(int,numeric,text), public.admin_fish_history(text), public.admin_economy_set(numeric,text)
  from public, anon, authenticated;
grant execute on function public.game_fish_catalog() to anon, authenticated;
grant execute on function public.admin_fish_list(), public.admin_fish_save(text,jsonb,text),
  public.admin_fish_set_enabled(text,boolean,text), public.admin_fish_delete(text,text),
  public.admin_fish_price_group(int,numeric,text), public.admin_fish_history(text), public.admin_economy_set(numeric,text)
  to authenticated;

insert into public.schema_migrations (version) values ('07_fish') on conflict do nothing;

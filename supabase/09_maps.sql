-- China Fishing — этап 7: карты и места клёва (зоны).
-- Выполнить ОДИН раз: Supabase → SQL Editor → New query → вставить всё → Run.
-- Нужны выполненные 01–08.

-- ---------- Карты ----------
create table if not exists public.maps (
  id          text primary key check (id ~ '^[a-z0-9_]{2,30}$'),
  name        text not null check (char_length(name) between 1 and 60),
  description text not null default '',
  min_x real not null, max_x real not null, min_z real not null, max_z real not null,   -- границы карты в метрах (для редактора зон)
  min_level   int  not null default 1 check (min_level between 1 and 99),
  enabled     boolean not null default true,
  tester_only boolean not null default false,
  is_builtin  boolean not null default true,
  sort        int  not null default 0,
  updated_at  timestamptz not null default now(),
  check (max_x > min_x), check (max_z > min_z)
);

-- ---------- Места клёва (зоны) ----------
create table if not exists public.fish_zones (
  id          text primary key check (id ~ '^[a-z0-9_]{2,40}$'),
  map_id      text not null references public.maps(id) on delete cascade,
  name        text not null check (char_length(name) between 1 and 60),
  shape       text not null check (shape in ('circle','rect','polygon')),
  geom        jsonb not null,            -- circle {cx,cz,r}; rect {x1,z1,x2,z2}; polygon {points:[[x,z],...]}
  depth_min   real check (depth_min >= 0),   -- NULL — без ограничения по глубине
  depth_max   real,
  bottom_type text not null default '',
  vegetation  text not null default '',
  bite_mult   real not null default 1 check (bite_mult between 0 and 5),    -- 0 — не клюёт; >1 — клюёт быстрее
  rare_mult   real not null default 1 check (rare_mult between 0 and 10),   -- множитель шанса необычных/редких/легендарных
  fish        jsonb not null default '[]'::jsonb,   -- [{ "id": "pike", "weight": 2 }]; пусто — рыба как на всей карте
  baits       text[] not null default '{}',         -- любимые наживки места (шанс ×1.5)
  notes       text not null default '',
  priority    int  not null default 0 check (priority between -100 and 100),   -- при пересечении побеждает больший
  enabled     boolean not null default true,
  updated_at  timestamptz not null default now(),
  check (depth_max is null or depth_min is null or depth_max >= depth_min)
);
create index if not exists fish_zones_map_idx on public.fish_zones(map_id);

alter table public.maps enable row level security;
alter table public.fish_zones enable row level security;
revoke all on public.maps, public.fish_zones from anon, authenticated;

-- Карты, которые уже есть в игре. Границы взяты из файлов карт.
insert into public.maps (id, name, description, min_x, max_x, min_z, max_z, sort) values
  ('lake',          'Озеро',              'Стартовая карта: озеро и рыбацкая деревня.',  -160, 160, -160, 160, 1),
  ('kamyshevskoe',  'Камышевское озеро',  'Озеро с домом, камышом и мостками.',           -20, 137, -42, 108, 2),
  ('amur',          'Река Амур',          'Большая река с островами и дорогами.',        -110, 110, -250, 250, 3)
on conflict (id) do nothing;

-- ---------- Права ----------
update public.admin_roles r set permissions = (
  select array(select distinct x from unnest(r.permissions || v.perms) as x)
) from (values
  ('main_admin',      array['maps.view','maps.edit']),
  ('admin',           array['maps.view','maps.edit']),
  ('content_manager', array['maps.view','maps.edit'])
) as v(role, perms) where r.role = v.role;

-- ---------- Проверка геометрии ----------
create or replace function public._zone_geom_ok(p_shape text, g jsonb) returns boolean
language plpgsql immutable as $$
declare pt jsonb; n int;
begin
  if p_shape = 'circle' then
    return g ? 'cx' and g ? 'cz' and g ? 'r' and (g->>'r')::real between 0.5 and 2000
       and abs((g->>'cx')::real) <= 5000 and abs((g->>'cz')::real) <= 5000;
  elsif p_shape = 'rect' then
    return g ? 'x1' and g ? 'z1' and g ? 'x2' and g ? 'z2'
       and (g->>'x2')::real > (g->>'x1')::real and (g->>'z2')::real > (g->>'z1')::real
       and abs((g->>'x1')::real) <= 5000 and abs((g->>'x2')::real) <= 5000
       and abs((g->>'z1')::real) <= 5000 and abs((g->>'z2')::real) <= 5000;
  elsif p_shape = 'polygon' then
    if jsonb_typeof(g->'points') <> 'array' then return false; end if;
    n := jsonb_array_length(g->'points');
    if n < 3 or n > 64 then return false; end if;
    for pt in select * from jsonb_array_elements(g->'points') loop
      if jsonb_typeof(pt) <> 'array' or jsonb_array_length(pt) <> 2 then return false; end if;
      if abs((pt->>0)::real) > 5000 or abs((pt->>1)::real) > 5000 then return false; end if;
    end loop;
    return true;
  end if;
  return false;
exception when others then return false;
end $$;

-- =====================================================================
-- ДЛЯ ИГРЫ: карты и зоны (не секретно, доступно и до входа)
-- =====================================================================
create or replace function public.game_zones_catalog() returns jsonb
language sql security definer set search_path = public stable as $$
  select jsonb_build_object(
    'maps', coalesce((select jsonb_agg(jsonb_build_object('id', m.id, 'name', m.name, 'min_level', m.min_level,
        'enabled', m.enabled, 'tester_only', m.tester_only) order by m.sort) from public.maps m), '[]'::jsonb),
    'zones', coalesce((select jsonb_agg(jsonb_build_object('id', z.id, 'map', z.map_id, 'name', z.name, 'shape', z.shape,
        'geom', z.geom,
        'pts', case when z.shape = 'polygon' then (select jsonb_agg(v.val order by p.i, v.j)
                 from jsonb_array_elements(z.geom->'points') with ordinality p(pt, i),
                      jsonb_array_elements(p.pt) with ordinality v(val, j)) else '[]'::jsonb end,
        'depth_min', coalesce(z.depth_min, -1), 'depth_max', coalesce(z.depth_max, -1), 'bite_mult', z.bite_mult, 'rare_mult', z.rare_mult,
        'fish', z.fish, 'baits', to_jsonb(z.baits), 'priority', z.priority) order by z.priority desc, z.id)
        from public.fish_zones z where z.enabled), '[]'::jsonb));
$$;

-- =====================================================================
-- ДЛЯ ПАНЕЛИ
-- =====================================================================
create or replace function public.admin_maps_list() returns jsonb
language plpgsql security definer set search_path = public as $$
begin
  if not public.has_perm('maps.view') then raise exception 'forbidden'; end if;
  return coalesce((select jsonb_agg(to_jsonb(m) || jsonb_build_object(
      'zones', (select count(*) from public.fish_zones z where z.map_id = m.id)) order by m.sort) from public.maps m), '[]'::jsonb);
end $$;

create or replace function public.admin_map_save(p_id text, p_data jsonb, p_reason text) returns void
language plpgsql security definer set search_path = public as $$
declare o public.maps; n public.maps;
begin
  if not public.has_perm('maps.edit') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  select * into o from public.maps where id = p_id;
  if o.id is null then raise exception 'map_not_found'; end if;
  n := o;
  n.name        := coalesce(nullif(trim(p_data->>'name'),''), o.name);
  n.description := coalesce(p_data->>'description', o.description);
  n.min_x := coalesce((p_data->>'min_x')::real, o.min_x); n.max_x := coalesce((p_data->>'max_x')::real, o.max_x);
  n.min_z := coalesce((p_data->>'min_z')::real, o.min_z); n.max_z := coalesce((p_data->>'max_z')::real, o.max_z);
  n.min_level   := coalesce((p_data->>'min_level')::int, o.min_level);
  n.enabled     := coalesce((p_data->>'enabled')::boolean, o.enabled);
  n.tester_only := coalesce((p_data->>'tester_only')::boolean, o.tester_only);
  if n.max_x <= n.min_x or n.max_z <= n.min_z then raise exception 'bad_bounds'; end if;
  if n.min_level not between 1 and 99 then raise exception 'bad_level'; end if;
  if (n.name, n.description, n.min_x, n.max_x, n.min_z, n.max_z, n.min_level, n.enabled, n.tester_only)
     is not distinct from (o.name, o.description, o.min_x, o.max_x, o.min_z, o.max_z, o.min_level, o.enabled, o.tester_only)
     then raise exception 'nothing_changed'; end if;
  update public.maps set name = n.name, description = n.description, min_x = n.min_x, max_x = n.max_x, min_z = n.min_z,
    max_z = n.max_z, min_level = n.min_level, enabled = n.enabled, tester_only = n.tester_only, updated_at = now() where id = p_id;
  perform public.audit_write('map.save', 'map', p_id, to_jsonb(o) - 'updated_at', to_jsonb(n) - 'updated_at', p_reason);
end $$;

create or replace function public.admin_zones_list(p_map text) returns jsonb
language plpgsql security definer set search_path = public as $$
begin
  if not public.has_perm('maps.view') then raise exception 'forbidden'; end if;
  return coalesce((select jsonb_agg(to_jsonb(z) order by z.priority desc, z.id)
    from public.fish_zones z where z.map_id = p_map), '[]'::jsonb);
end $$;

create or replace function public.admin_zone_save(p_id text, p_map text, p_data jsonb, p_reason text) returns void
language plpgsql security definer set search_path = public as $$
declare o public.fish_zones; n public.fish_zones; is_new boolean; e jsonb; b text;
begin
  if not public.has_perm('maps.edit') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  if p_id !~ '^[a-z0-9_]{2,40}$' then raise exception 'bad_zone_id'; end if;
  if not exists (select 1 from public.maps where id = p_map) then raise exception 'map_not_found'; end if;
  select * into o from public.fish_zones where id = p_id;
  is_new := o.id is null;
  if not is_new and o.map_id <> p_map then raise exception 'zone_id_taken'; end if;

  n.id := p_id; n.map_id := p_map;
  n.name        := coalesce(nullif(trim(p_data->>'name'),''), o.name);
  n.shape       := coalesce(p_data->>'shape', o.shape);
  n.geom        := coalesce(p_data->'geom', o.geom);
  n.depth_min   := case when p_data ? 'depth_min' then (p_data->>'depth_min')::real else o.depth_min end;
  n.depth_max   := case when p_data ? 'depth_max' then (p_data->>'depth_max')::real else o.depth_max end;
  n.bottom_type := coalesce(p_data->>'bottom_type', o.bottom_type, '');
  n.vegetation  := coalesce(p_data->>'vegetation', o.vegetation, '');
  n.bite_mult   := coalesce((p_data->>'bite_mult')::real, o.bite_mult, 1);
  n.rare_mult   := coalesce((p_data->>'rare_mult')::real, o.rare_mult, 1);
  n.fish        := coalesce(p_data->'fish', o.fish, '[]'::jsonb);
  n.notes       := coalesce(p_data->>'notes', o.notes, '');
  n.priority    := coalesce((p_data->>'priority')::int, o.priority, 0);
  n.enabled     := coalesce((p_data->>'enabled')::boolean, o.enabled, true);
  if p_data ? 'baits' then
    n.baits := coalesce(array(select distinct trim(x) from jsonb_array_elements_text(p_data->'baits') x where trim(x) <> ''), '{}');
  else n.baits := coalesce(o.baits, '{}'); end if;

  if n.name is null or n.shape is null or n.geom is null then raise exception 'zone_fields_required'; end if;
  if not public._zone_geom_ok(n.shape, n.geom) then raise exception 'bad_geometry'; end if;
  if n.bite_mult not between 0 and 5 or n.rare_mult not between 0 and 10 then raise exception 'bad_mult'; end if;
  if n.depth_min is not null and n.depth_max is not null and n.depth_max < n.depth_min then raise exception 'bad_depth'; end if;
  if jsonb_typeof(n.fish) <> 'array' or jsonb_array_length(n.fish) > 40 then raise exception 'bad_zone_fish'; end if;
  for e in select * from jsonb_array_elements(n.fish) loop
    if jsonb_typeof(e) <> 'object' or not exists (select 1 from public.fish where id = e->>'id')
       or coalesce((e->>'weight')::real, -1) not between 0 and 100 then raise exception 'bad_zone_fish'; end if;
  end loop;
  foreach b in array n.baits loop
    if b !~ '^[a-z0-9_]{2,40}$' then raise exception 'bad_bait_id'; end if;
  end loop;

  if not is_new and (n.name, n.shape, n.geom, n.depth_min, n.depth_max, n.bottom_type, n.vegetation, n.bite_mult, n.rare_mult,
       n.fish, n.baits, n.notes, n.priority, n.enabled)
     is not distinct from (o.name, o.shape, o.geom, o.depth_min, o.depth_max, o.bottom_type, o.vegetation, o.bite_mult, o.rare_mult,
       o.fish, o.baits, o.notes, o.priority, o.enabled) then raise exception 'nothing_changed'; end if;

  insert into public.fish_zones (id, map_id, name, shape, geom, depth_min, depth_max, bottom_type, vegetation, bite_mult, rare_mult,
      fish, baits, notes, priority, enabled)
    values (n.id, n.map_id, n.name, n.shape, n.geom, n.depth_min, n.depth_max, n.bottom_type, n.vegetation, n.bite_mult, n.rare_mult,
      n.fish, n.baits, n.notes, n.priority, n.enabled)
  on conflict (id) do update set name = excluded.name, shape = excluded.shape, geom = excluded.geom, depth_min = excluded.depth_min,
      depth_max = excluded.depth_max, bottom_type = excluded.bottom_type, vegetation = excluded.vegetation,
      bite_mult = excluded.bite_mult, rare_mult = excluded.rare_mult, fish = excluded.fish, baits = excluded.baits,
      notes = excluded.notes, priority = excluded.priority, enabled = excluded.enabled, updated_at = now();

  if is_new then perform public.audit_write('zone.create', 'zone', p_id, null, to_jsonb(n) - 'updated_at', p_reason);
  else perform public.audit_write('zone.save', 'zone', p_id, to_jsonb(o) - 'updated_at', to_jsonb(n) - 'updated_at', p_reason); end if;
end $$;

create or replace function public.admin_zone_delete(p_id text, p_reason text) returns void
language plpgsql security definer set search_path = public as $$
declare o public.fish_zones;
begin
  if not public.has_perm('maps.edit') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  select * into o from public.fish_zones where id = p_id;
  if o.id is null then raise exception 'zone_not_found'; end if;
  delete from public.fish_zones where id = p_id;
  perform public.audit_write('zone.delete', 'zone', p_id, to_jsonb(o) - 'updated_at', null, p_reason);
end $$;

create or replace function public.admin_zone_history(p_id text) returns jsonb
language plpgsql security definer set search_path = public as $$
begin
  if not public.has_perm('maps.view') then raise exception 'forbidden'; end if;
  return coalesce((select jsonb_agg(row_to_json(t)) from (
    select created_at, admin_email, action, old_value, new_value, reason
    from public.audit_log where object_type = 'zone' and object_id = p_id order by id desc limit 50) t), '[]'::jsonb);
end $$;

-- ---------- Права на вызов ----------
revoke execute on function public.game_zones_catalog(), public.admin_maps_list(), public.admin_map_save(text,jsonb,text),
  public.admin_zones_list(text), public.admin_zone_save(text,text,jsonb,text), public.admin_zone_delete(text,text),
  public.admin_zone_history(text), public._zone_geom_ok(text,jsonb) from public, anon, authenticated;
grant execute on function public.game_zones_catalog() to anon, authenticated;
grant execute on function public.admin_maps_list(), public.admin_map_save(text,jsonb,text), public.admin_zones_list(text),
  public.admin_zone_save(text,text,jsonb,text), public.admin_zone_delete(text,text), public.admin_zone_history(text)
  to authenticated;

insert into public.schema_migrations (version) values ('09_maps') on conflict do nothing;

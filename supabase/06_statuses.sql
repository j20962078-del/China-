-- China Fishing — этап 3: статусы игроков, тестировщики, шаблоны и персональные права.
-- Выполнить ОДИН раз: Supabase → SQL Editor → New query → вставить всё → Run.
-- Нужны выполненные 01–05.

-- ---------- Ревизия уровня/опыта (чтобы игра применяла правку из панели один раз) ----------
alter table public.profiles add column if not exists stats_rev int not null default 0;

-- ---------- Статусы (они же шаблоны прав и группы) ----------
create table if not exists public.player_statuses (
  id           text primary key check (id ~ '^[a-z0-9_]{2,24}$'),
  title        text not null check (char_length(title) between 1 and 40),
  description  text not null default '',
  color        text not null default '#8a97b1' check (color ~ '^#[0-9a-fA-F]{6}$'),
  icon         text not null default '',
  show_in_game boolean not null default true,
  permissions  text[] not null default '{}',   -- права, которые даёт статус (ключи вида maps.all, tackle.test)
  created_at   timestamptz not null default now()
);

-- Выдача статуса игроку (со сроком действия)
create table if not exists public.player_status_grants (
  id         bigint generated always as identity primary key,
  user_id    uuid not null references auth.users(id) on delete cascade,
  status_id  text not null references public.player_statuses(id) on delete cascade,
  granted_by uuid,
  granted_at timestamptz not null default now(),
  expires_at timestamptz,
  reason     text,
  unique (user_id, status_id)
);
create index if not exists player_status_grants_status on public.player_status_grants (status_id);

-- Персональное включение/отключение права игроку (сильнее статусов)
create table if not exists public.player_perm_overrides (
  user_id uuid not null references auth.users(id) on delete cascade,
  perm    text not null check (perm ~ '^[a-z0-9_.]{2,40}$'),
  allowed boolean not null,
  reason  text,
  set_by  uuid,
  set_at  timestamptz not null default now(),
  primary key (user_id, perm)
);

alter table public.player_statuses       enable row level security;
alter table public.player_status_grants  enable row level security;
alter table public.player_perm_overrides enable row level security;
revoke all on public.player_statuses, public.player_status_grants, public.player_perm_overrides from anon, authenticated;

-- Примеры статусов из ТЗ (без прав: настраиваются в панели). Можно удалить или изменить.
insert into public.player_statuses (id, title, description, color) values
  ('tester',          'Tester',          'Тестировщик',               '#22c55e'),
  ('vip',             'VIP',             'VIP-игрок',                 '#f59e0b'),
  ('premium',         'Premium',         'Premium-игрок',             '#a855f7'),
  ('moderator',       'Moderator',       'Модератор',                 '#3b82f6'),
  ('developer',       'Developer',       'Разработчик',               '#ef4444'),
  ('team',            'Team',            'Команда проекта',           '#06b6d4'),
  ('content_creator', 'Content Creator', 'Создатель контента',        '#ec4899'),
  ('closed_beta',     'Closed Beta',     'Участник закрытой беты',    '#14b8a6'),
  ('verified',        'Verified',        'Проверенный игрок',         '#60a5fa')
on conflict (id) do nothing;

-- ---------- Права админов ----------
update public.admin_roles r set permissions = (
  select array(select distinct x from unnest(r.permissions || v.perms) as x)
) from (values
  ('main_admin',     array['statuses.manage','statuses.grant']),
  ('admin',          array['statuses.grant']),
  ('tester_manager', array['statuses.grant'])
) as v(role, perms) where r.role = v.role;

-- ---------- Действующие права игрока: статусы + персональные переопределения ----------
create or replace function public.effective_perms(p_user uuid) returns text[]
language sql security definer set search_path = public stable as $$
  select coalesce(array_agg(distinct p), '{}') from (
    select unnest(s.permissions) as p
      from public.player_status_grants g join public.player_statuses s on s.id = g.status_id
     where g.user_id = p_user and (g.expires_at is null or g.expires_at > now())
    union
    select perm from public.player_perm_overrides where user_id = p_user and allowed
  ) x
  where p not in (select perm from public.player_perm_overrides where user_id = p_user and not allowed);
$$;

-- =====================================================================
-- ДЛЯ ИГРЫ: мои статусы и права
-- =====================================================================
create or replace function public.my_access() returns jsonb
language sql security definer set search_path = public stable as $$
  select jsonb_build_object(
    'statuses', coalesce((select jsonb_agg(jsonb_build_object('id', s.id, 'title', s.title, 'color', s.color, 'icon', s.icon)
                                           order by g.granted_at)
        from public.player_status_grants g join public.player_statuses s on s.id = g.status_id
        where g.user_id = auth.uid() and s.show_in_game and (g.expires_at is null or g.expires_at > now())), '[]'::jsonb),
    'permissions', to_jsonb(public.effective_perms(auth.uid())));
$$;

-- =====================================================================
-- ДЛЯ ПАНЕЛИ
-- =====================================================================
create or replace function public.admin_statuses_list() returns jsonb
language plpgsql security definer set search_path = public as $$
begin
  if not (public.has_perm('statuses.grant') or public.has_perm('statuses.manage')) then raise exception 'forbidden'; end if;
  return coalesce((select jsonb_agg(row_to_json(t) order by t.created_at) from (
    select s.id, s.title, s.description, s.color, s.icon, s.show_in_game, s.permissions, s.created_at,
           (select count(*) from public.player_status_grants g
             where g.status_id = s.id and (g.expires_at is null or g.expires_at > now())) as holders
    from public.player_statuses s) t), '[]'::jsonb);
end $$;

create or replace function public.admin_status_save(p_id text, p_title text, p_desc text, p_color text,
  p_icon text, p_show boolean, p_perms text[], p_reason text) returns void
language plpgsql security definer set search_path = public as $$
declare o public.player_statuses; perms text[];
begin
  if not public.has_perm('statuses.manage') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  if p_id !~ '^[a-z0-9_]{2,24}$' then raise exception 'bad_status_id'; end if;
  if coalesce(trim(p_title),'') = '' or char_length(p_title) > 40 then raise exception 'bad_title'; end if;
  if p_color !~ '^#[0-9a-fA-F]{6}$' then raise exception 'bad_color'; end if;
  perms := coalesce((select array_agg(distinct trim(x)) from unnest(coalesce(p_perms,'{}')) x where trim(x) <> ''), '{}');
  if exists (select 1 from unnest(perms) x where x !~ '^[a-z0-9_.]{2,40}$') then raise exception 'bad_perm_key'; end if;
  select * into o from public.player_statuses where id = p_id;
  insert into public.player_statuses (id, title, description, color, icon, show_in_game, permissions)
    values (p_id, trim(p_title), coalesce(p_desc,''), p_color, coalesce(p_icon,''), coalesce(p_show,true), perms)
  on conflict (id) do update set title = excluded.title, description = excluded.description, color = excluded.color,
    icon = excluded.icon, show_in_game = excluded.show_in_game, permissions = excluded.permissions;
  perform public.audit_write('status.save', 'status', p_id,
    case when o.id is null then null else to_jsonb(o) - 'created_at' end,
    jsonb_build_object('title', trim(p_title), 'color', p_color, 'show', coalesce(p_show,true), 'permissions', perms), p_reason);
end $$;

create or replace function public.admin_status_delete(p_id text, p_reason text) returns void
language plpgsql security definer set search_path = public as $$
declare o public.player_statuses; n bigint;
begin
  if not public.has_perm('statuses.manage') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  select * into o from public.player_statuses where id = p_id;
  if o.id is null then raise exception 'status_not_found'; end if;
  select count(*) into n from public.player_status_grants where status_id = p_id;
  delete from public.player_statuses where id = p_id;
  perform public.audit_write('status.delete', 'status', p_id, to_jsonb(o) - 'created_at', jsonb_build_object('holders_removed', n), p_reason);
end $$;

-- Выдать статус одному игроку; p_days = NULL — бессрочно
create or replace function public.admin_status_grant(p_user uuid, p_status text, p_days int, p_reason text) returns void
language plpgsql security definer set search_path = public as $$
declare pno bigint; exp timestamptz;
begin
  if not public.has_perm('statuses.grant') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  if p_days is not null and p_days < 1 then raise exception 'bad_duration'; end if;
  if not exists (select 1 from public.player_statuses where id = p_status) then raise exception 'status_not_found'; end if;
  select player_no into pno from public.profiles where id = p_user;
  if pno is null then raise exception 'player_not_found'; end if;
  exp := case when p_days is null then null else now() + make_interval(days => p_days) end;
  insert into public.player_status_grants (user_id, status_id, granted_by, expires_at, reason)
    values (p_user, p_status, auth.uid(), exp, p_reason)
  on conflict (user_id, status_id) do update set expires_at = excluded.expires_at, granted_by = excluded.granted_by,
    granted_at = now(), reason = excluded.reason;
  perform public.audit_write('status.grant', 'player', pno::text, null,
    jsonb_build_object('status', p_status, 'days', p_days), p_reason);
end $$;

create or replace function public.admin_status_revoke(p_user uuid, p_status text, p_reason text) returns void
language plpgsql security definer set search_path = public as $$
declare pno bigint;
begin
  if not public.has_perm('statuses.grant') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  select player_no into pno from public.profiles where id = p_user;
  if pno is null then raise exception 'player_not_found'; end if;
  delete from public.player_status_grants where user_id = p_user and status_id = p_status;
  if not found then raise exception 'not_granted'; end if;
  perform public.audit_write('status.revoke', 'player', pno::text, jsonb_build_object('status', p_status), null, p_reason);
end $$;

-- Массовая выдача по списку ID игроков (player_no). Возвращает, сколько выдано и каких ID не нашли.
create or replace function public.admin_status_grant_many(p_status text, p_player_nos bigint[], p_days int, p_reason text) returns jsonb
language plpgsql security definer set search_path = public as $$
declare exp timestamptz; n int; missing bigint[];
begin
  if not public.has_perm('statuses.grant') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  if p_days is not null and p_days < 1 then raise exception 'bad_duration'; end if;
  if coalesce(array_length(p_player_nos,1),0) = 0 or array_length(p_player_nos,1) > 500 then raise exception 'bad_list'; end if;
  if not exists (select 1 from public.player_statuses where id = p_status) then raise exception 'status_not_found'; end if;
  exp := case when p_days is null then null else now() + make_interval(days => p_days) end;
  insert into public.player_status_grants (user_id, status_id, granted_by, expires_at, reason)
    select p.id, p_status, auth.uid(), exp, p_reason from public.profiles p where p.player_no = any(p_player_nos)
  on conflict (user_id, status_id) do update set expires_at = excluded.expires_at, granted_by = excluded.granted_by,
    granted_at = now(), reason = excluded.reason;
  get diagnostics n = row_count;
  select coalesce(array_agg(x), '{}') into missing from unnest(p_player_nos) x
    where not exists (select 1 from public.profiles p where p.player_no = x);
  perform public.audit_write('status.grant_many', 'status', p_status, null,
    jsonb_build_object('granted', n, 'days', p_days, 'missing', missing), p_reason);
  return jsonb_build_object('granted', n, 'missing', to_jsonb(missing));
end $$;

-- Игроки со статусом
create or replace function public.admin_status_holders(p_status text) returns jsonb
language plpgsql security definer set search_path = public as $$
begin
  if not (public.has_perm('statuses.grant') or public.has_perm('statuses.manage')) then raise exception 'forbidden'; end if;
  return coalesce((select jsonb_agg(row_to_json(t) order by t.player_no) from (
    select p.id, p.player_no, p.nickname, g.expires_at
    from public.player_status_grants g join public.profiles p on p.id = g.user_id
    where g.status_id = p_status and (g.expires_at is null or g.expires_at > now())
    limit 300) t), '[]'::jsonb);
end $$;

-- Выдать валюту всем, у кого есть статус (например, всем тестировщикам). Только выдача.
create or replace function public.admin_wallet_grant_by_status(p_status text, p_silver bigint, p_gold bigint, p_reason text) returns jsonb
language plpgsql security definer set search_path = public as $$
declare s bigint := coalesce(p_silver,0); g bigint := coalesce(p_gold,0); done int := 0; skipped int := 0; r record; w public.wallets;
        ns bigint; ng bigint;
begin
  if not public.has_perm('economy.currency') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  if s < 0 or g < 0 or s > 2000000000 or g > 2000000000 or (s = 0 and g = 0) then raise exception 'bad_amount'; end if;
  if not exists (select 1 from public.player_statuses where id = p_status) then raise exception 'status_not_found'; end if;
  for r in select g2.user_id from public.player_status_grants g2
            where g2.status_id = p_status and (g2.expires_at is null or g2.expires_at > now()) loop
    select * into w from public.wallets where user_id = r.user_id for update;
    if not found then skipped := skipped + 1; continue; end if;
    ns := least(w.silver + s, 2000000000); ng := least(w.gold + g, 2000000000);
    update public.wallets set silver = ns, gold = ng, updated_at = now() where user_id = r.user_id;
    insert into public.wallet_ledger (user_id, source, admin_id, delta_silver, delta_gold, silver_after, gold_after, reason)
      values (r.user_id, 'admin', auth.uid(), ns - w.silver, ng - w.gold, ns, ng, p_reason);
    done := done + 1;
  end loop;
  perform public.audit_write('wallet.grant_by_status', 'status', p_status, null,
    jsonb_build_object('silver', s, 'gold', g, 'players', done, 'skipped_no_wallet', skipped), p_reason);
  return jsonb_build_object('players', done, 'skipped', skipped);
end $$;

-- Доступ конкретного игрока: статусы, переопределения, итоговые права
create or replace function public.admin_player_access(p_user uuid) returns jsonb
language plpgsql security definer set search_path = public as $$
begin
  if not public.has_perm('players.view') then raise exception 'forbidden'; end if;
  return jsonb_build_object(
    'statuses', coalesce((select jsonb_agg(jsonb_build_object('id', s.id, 'title', s.title, 'color', s.color,
                  'expires_at', g.expires_at, 'active', (g.expires_at is null or g.expires_at > now())) order by g.granted_at)
        from public.player_status_grants g join public.player_statuses s on s.id = g.status_id where g.user_id = p_user), '[]'::jsonb),
    'overrides', coalesce((select jsonb_agg(jsonb_build_object('perm', perm, 'allowed', allowed, 'reason', reason) order by perm)
        from public.player_perm_overrides where user_id = p_user), '[]'::jsonb),
    'effective', to_jsonb(public.effective_perms(p_user)));
end $$;

-- p_allowed: true — включить, false — отключить, NULL — убрать переопределение
create or replace function public.admin_player_perm_set(p_user uuid, p_perm text, p_allowed boolean, p_reason text) returns void
language plpgsql security definer set search_path = public as $$
declare pno bigint;
begin
  if not public.has_perm('statuses.grant') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  if p_perm !~ '^[a-z0-9_.]{2,40}$' then raise exception 'bad_perm_key'; end if;
  select player_no into pno from public.profiles where id = p_user;
  if pno is null then raise exception 'player_not_found'; end if;
  if p_allowed is null then
    delete from public.player_perm_overrides where user_id = p_user and perm = p_perm;
  else
    insert into public.player_perm_overrides (user_id, perm, allowed, reason, set_by) values (p_user, p_perm, p_allowed, p_reason, auth.uid())
    on conflict (user_id, perm) do update set allowed = excluded.allowed, reason = excluded.reason, set_by = excluded.set_by, set_at = now();
  end if;
  perform public.audit_write('perm.override', 'player', pno::text, null,
    jsonb_build_object('perm', p_perm, 'allowed', p_allowed), p_reason);
end $$;

-- ---------- Обновлённый список игроков: добавлены статусы ----------
create or replace function public.admin_players_list(p_search text default '', p_limit int default 50, p_offset int default 0) returns jsonb
language plpgsql security definer set search_path = public as $$
declare q text := lower(trim(coalesce(p_search,'')));
begin
  if not public.has_perm('players.view') then raise exception 'forbidden'; end if;
  return coalesce((select jsonb_agg(row_to_json(t)) from (
    select p.id, p.player_no, p.nickname, p.level, p.xp, p.created_at, p.last_login, p.last_seen,
           (p.last_seen > now() - interval '5 minutes') as online,
           public.is_banned(p) as banned,
           (p.chat_muted_until is not null and p.chat_muted_until > now()) as muted,
           exists (select 1 from public.admin_users a where a.user_id = p.id) as is_admin,
           coalesce((select jsonb_agg(s.title order by g.granted_at)
                       from public.player_status_grants g join public.player_statuses s on s.id = g.status_id
                      where g.user_id = p.id and (g.expires_at is null or g.expires_at > now())), '[]'::jsonb) as statuses
    from public.profiles p
    where q = '' or p.player_no::text = q or position(q in lower(p.nickname)) > 0
    order by p.player_no desc
    limit least(greatest(p_limit,1),200) offset greatest(p_offset,0)
  ) t), '[]'::jsonb);
end $$;

-- ---------- Изменение уровня/опыта: теперь с ревизией, которую увидит игра ----------
create or replace function public.admin_player_update(p_id uuid, p_nickname text, p_level int, p_xp bigint, p_reason text) returns void
language plpgsql security definer set search_path = public as $$
declare o public.profiles; n_nick text; stats_changed boolean;
begin
  if not public.has_perm('players.edit') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  select * into o from public.profiles where id = p_id for update;
  if not found then raise exception 'player_not_found'; end if;
  n_nick := nullif(trim(coalesce(p_nickname,'')), '');
  if n_nick is not null and n_nick <> o.nickname then
    if n_nick !~ '^[A-Za-zА-Яа-яЁё0-9_]{3,16}$' then raise exception 'bad_nickname'; end if;
    if public.nick_reserved(n_nick) then raise exception 'reserved_nickname'; end if;
    if exists (select 1 from public.profiles where lower(nickname) = lower(n_nick) and id <> p_id) then
      raise exception 'nickname_taken';
    end if;
  end if;
  if p_level is not null and (p_level < 1 or p_level > 99) then raise exception 'bad_level'; end if;
  if p_xp is not null and p_xp < 0 then raise exception 'bad_xp'; end if;
  stats_changed := (p_level is not null and p_level <> o.level) or (p_xp is not null and p_xp <> o.xp);
  update public.profiles set
    nickname  = coalesce(n_nick, nickname),
    level     = coalesce(p_level, level),
    xp        = coalesce(p_xp, xp),
    stats_rev = stats_rev + case when stats_changed then 1 else 0 end
  where id = p_id;
  perform public.audit_write('player.update', 'player', o.player_no::text,
    jsonb_build_object('nickname', o.nickname, 'level', o.level, 'xp', o.xp),
    jsonb_build_object('nickname', coalesce(n_nick, o.nickname), 'level', coalesce(p_level, o.level), 'xp', coalesce(p_xp, o.xp)),
    p_reason);
end $$;

-- ---------- Dashboard: теперь с тестировщиками и заблокированными ----------
create or replace function public.admin_dashboard() returns jsonb
language plpgsql security definer set search_path = public as $$
begin
  if not public.has_perm('dashboard.view') then raise exception 'forbidden'; end if;
  return jsonb_build_object(
    'players_total',  (select count(*) from public.profiles),
    'players_online', (select count(*) from public.profiles where last_seen > now() - interval '5 minutes'),
    'players_today',  (select count(*) from public.profiles where last_login >= date_trunc('day', now())),
    'new_today',      (select count(*) from public.profiles where created_at >= date_trunc('day', now())),
    'avg_level',      (select coalesce(round(avg(level)::numeric, 1), 0) from public.profiles),
    'chat_today',     (select count(*) from public.chat_messages where created_at >= date_trunc('day', now())),
    'admins_total',   (select count(*) from public.admin_users),
    'testers',        (select count(*) from public.player_status_grants g
                        where g.status_id = 'tester' and (g.expires_at is null or g.expires_at > now())),
    'banned',         (select count(*) from public.profiles p where public.is_banned(p)),
    'db_ok',          true,
    'server_time',    now()
  );
end $$;

-- ---------- Права на вызов ----------
revoke execute on function public.effective_perms(uuid), public.my_access(),
  public.admin_statuses_list(), public.admin_status_save(text,text,text,text,text,boolean,text[],text),
  public.admin_status_delete(text,text), public.admin_status_grant(uuid,text,int,text),
  public.admin_status_revoke(uuid,text,text), public.admin_status_grant_many(text,bigint[],int,text),
  public.admin_status_holders(text), public.admin_wallet_grant_by_status(text,bigint,bigint,text),
  public.admin_player_access(uuid), public.admin_player_perm_set(uuid,text,boolean,text)
  from public, anon, authenticated;
grant execute on function public.my_access(),
  public.admin_statuses_list(), public.admin_status_save(text,text,text,text,text,boolean,text[],text),
  public.admin_status_delete(text,text), public.admin_status_grant(uuid,text,int,text),
  public.admin_status_revoke(uuid,text,text), public.admin_status_grant_many(text,bigint[],int,text),
  public.admin_status_holders(text), public.admin_wallet_grant_by_status(text,bigint,bigint,text),
  public.admin_player_access(uuid), public.admin_player_perm_set(uuid,text,boolean,text)
  to authenticated;

insert into public.schema_migrations (version) values ('06_statuses') on conflict do nothing;

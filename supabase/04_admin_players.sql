-- China Fishing — админ-панель, этап 2a: игроки, блокировки, ограничение чата.
-- Выполнить ОДИН раз: Supabase → SQL Editor → New query → вставить всё → Run.
-- Нужен уже выполненный 03_admin_core.sql.

-- ---------- Поля блокировок в профиле ----------
alter table public.profiles
  add column if not exists banned_until     timestamptz,
  add column if not exists ban_permanent    boolean not null default false,
  add column if not exists ban_reason       text,
  add column if not exists chat_muted_until timestamptz,
  add column if not exists chat_mute_reason text;

-- ---------- Новые права для ролей ----------
update public.admin_roles r set permissions = (
  select array(select distinct x from unnest(r.permissions || v.perms) as x)
) from (values
  ('main_admin', array['players.view','players.edit','players.ban','chat.mute']),
  ('admin',      array['players.view','players.edit','players.ban','chat.mute']),
  ('moderator',  array['players.view','players.ban','chat.mute']),
  ('tester_manager', array['players.view'])
) as v(role, perms) where r.role = v.role;

-- ---------- Служебное: статус блокировки ----------
create or replace function public.is_banned(p public.profiles) returns boolean
language sql immutable as $$
  select p.ban_permanent or (p.banned_until is not null and p.banned_until > now());
$$;

-- ---------- Список игроков ----------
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
           exists (select 1 from public.admin_users a where a.user_id = p.id) as is_admin
    from public.profiles p
    where q = '' or p.player_no::text = q or position(q in lower(p.nickname)) > 0
    order by p.player_no desc
    limit least(greatest(p_limit,1),200) offset greatest(p_offset,0)
  ) t), '[]'::jsonb);
end $$;

-- ---------- Профиль игрока ----------
create or replace function public.admin_player_get(p_id uuid) returns jsonb
language plpgsql security definer set search_path = public as $$
declare r jsonb;
begin
  if not public.has_perm('players.view') then raise exception 'forbidden'; end if;
  select to_jsonb(p) || jsonb_build_object(
      'email', (select email from auth.users where id = p.id),
      'banned', public.is_banned(p),
      'muted', (p.chat_muted_until is not null and p.chat_muted_until > now()),
      'chat_count', (select count(*) from public.chat_messages c where c.user_id = p.id))
    into r from public.profiles p where p.id = p_id;
  if r is null then raise exception 'player_not_found'; end if;
  return r;
end $$;

-- ---------- Изменение ника, уровня, опыта (NULL = не менять) ----------
create or replace function public.admin_player_update(p_id uuid, p_nickname text, p_level int, p_xp bigint, p_reason text) returns void
language plpgsql security definer set search_path = public as $$
declare o public.profiles; n_nick text;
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
  if p_level is not null and (p_level < 1 or p_level > 999) then raise exception 'bad_level'; end if;
  if p_xp is not null and p_xp < 0 then raise exception 'bad_xp'; end if;
  update public.profiles set
    nickname = coalesce(n_nick, nickname),
    level    = coalesce(p_level, level),
    xp       = coalesce(p_xp, xp)
  where id = p_id;
  perform public.audit_write('player.update', 'player', o.player_no::text,
    jsonb_build_object('nickname', o.nickname, 'level', o.level, 'xp', o.xp),
    jsonb_build_object('nickname', coalesce(n_nick, o.nickname), 'level', coalesce(p_level, o.level), 'xp', coalesce(p_xp, o.xp)),
    p_reason);
end $$;

-- ---------- Блокировка ----------
create or replace function public.admin_player_ban(p_id uuid, p_hours int, p_permanent boolean, p_reason text) returns void
language plpgsql security definer set search_path = public as $$
declare o public.profiles;
begin
  if not public.has_perm('players.ban') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  if not coalesce(p_permanent,false) and (p_hours is null or p_hours < 1) then raise exception 'bad_duration'; end if;
  if exists (select 1 from public.admin_users where user_id = p_id) then raise exception 'cannot_ban_admin'; end if;
  select * into o from public.profiles where id = p_id for update;
  if not found then raise exception 'player_not_found'; end if;
  update public.profiles set
    ban_permanent = coalesce(p_permanent,false),
    banned_until  = case when coalesce(p_permanent,false) then null else now() + make_interval(hours => p_hours) end,
    ban_reason    = p_reason
  where id = p_id;
  perform public.audit_write('player.ban', 'player', o.player_no::text,
    jsonb_build_object('banned', public.is_banned(o)),
    jsonb_build_object('permanent', coalesce(p_permanent,false), 'hours', p_hours), p_reason);
end $$;

create or replace function public.admin_player_unban(p_id uuid, p_reason text) returns void
language plpgsql security definer set search_path = public as $$
declare o public.profiles;
begin
  if not public.has_perm('players.ban') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  select * into o from public.profiles where id = p_id for update;
  if not found then raise exception 'player_not_found'; end if;
  update public.profiles set ban_permanent = false, banned_until = null, ban_reason = null where id = p_id;
  perform public.audit_write('player.unban', 'player', o.player_no::text,
    jsonb_build_object('banned', public.is_banned(o), 'reason', o.ban_reason), jsonb_build_object('banned', false), p_reason);
end $$;

-- ---------- Ограничение чата ----------
create or replace function public.admin_player_mute(p_id uuid, p_minutes int, p_reason text) returns void
language plpgsql security definer set search_path = public as $$
declare o public.profiles;
begin
  if not public.has_perm('chat.mute') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  if p_minutes is null or p_minutes < 1 then raise exception 'bad_duration'; end if;
  select * into o from public.profiles where id = p_id for update;
  if not found then raise exception 'player_not_found'; end if;
  update public.profiles set chat_muted_until = now() + make_interval(mins => p_minutes), chat_mute_reason = p_reason where id = p_id;
  perform public.audit_write('player.mute', 'player', o.player_no::text, null, jsonb_build_object('minutes', p_minutes), p_reason);
end $$;

create or replace function public.admin_player_unmute(p_id uuid, p_reason text) returns void
language plpgsql security definer set search_path = public as $$
declare o public.profiles;
begin
  if not public.has_perm('chat.mute') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  select * into o from public.profiles where id = p_id for update;
  if not found then raise exception 'player_not_found'; end if;
  update public.profiles set chat_muted_until = null, chat_mute_reason = null where id = p_id;
  perform public.audit_write('player.unmute', 'player', o.player_no::text, null, null, p_reason);
end $$;

-- ---------- Серверная защита чата: заблокированные и замьюченные писать не могут ----------
-- Имя начинается с "chat_a", поэтому триггер срабатывает раньше остальных триггеров чата.
create or replace function public.chat_block_check() returns trigger
language plpgsql security definer set search_path = public as $$
declare p public.profiles;
begin
  select * into p from public.profiles where id = new.user_id;
  if found then
    if public.is_banned(p) then raise exception 'account_banned'; end if;
    if p.chat_muted_until is not null and p.chat_muted_until > now() then raise exception 'chat_muted'; end if;
  end if;
  return new;
end $$;

drop trigger if exists chat_a_block on public.chat_messages;
create trigger chat_a_block before insert on public.chat_messages
  for each row execute function public.chat_block_check();

-- ---------- Права на вызов ----------
revoke execute on function public.is_banned(public.profiles), public.chat_block_check(),
  public.admin_players_list(text,int,int), public.admin_player_get(uuid),
  public.admin_player_update(uuid,text,int,bigint,text), public.admin_player_ban(uuid,int,boolean,text),
  public.admin_player_unban(uuid,text), public.admin_player_mute(uuid,int,text), public.admin_player_unmute(uuid,text)
  from public, anon, authenticated;
grant execute on function public.admin_players_list(text,int,int), public.admin_player_get(uuid),
  public.admin_player_update(uuid,text,int,bigint,text), public.admin_player_ban(uuid,int,boolean,text),
  public.admin_player_unban(uuid,text), public.admin_player_mute(uuid,int,text), public.admin_player_unmute(uuid,text)
  to authenticated;

insert into public.schema_migrations (version) values ('04_admin_players') on conflict do nothing;

-- China Fishing — админ-панель, этап 1: роли, администраторы, журнал действий, версии конфигурации.
-- Выполнить ОДИН раз: Supabase → SQL Editor → New query → вставить всё → Run.
-- Нужны уже выполненные 01_accounts.sql и 02_chat.sql.

-- ---------- Миграции ----------
create table if not exists public.schema_migrations (
  version    text primary key,
  applied_at timestamptz not null default now()
);

-- ---------- Роли ----------
create table if not exists public.admin_roles (
  role        text primary key,
  title       text not null,
  permissions text[] not null default '{}'
);

insert into public.admin_roles (role, title, permissions) values
  ('owner',           'Владелец',             array['*']),
  ('main_admin',      'Главный администратор', array['dashboard.view','audit.view']),
  ('admin',           'Администратор',        array['dashboard.view']),
  ('moderator',       'Модератор',            array['dashboard.view']),
  ('content_manager', 'Контент-менеджер',     array['dashboard.view']),
  ('economy_manager', 'Менеджер экономики',   array['dashboard.view']),
  ('tester_manager',  'Менеджер тестеров',    array['dashboard.view'])
on conflict (role) do nothing;

-- ---------- Администраторы ----------
create table if not exists public.admin_users (
  user_id    uuid primary key references auth.users(id) on delete cascade,
  role       text not null references public.admin_roles(role),
  created_at timestamptz not null default now(),
  created_by uuid
);

-- ---------- Журнал действий (нельзя изменить или удалить) ----------
create table if not exists public.audit_log (
  id          bigint generated always as identity primary key,
  admin_id    uuid,
  admin_email text,
  action      text not null,
  object_type text,
  object_id   text,
  old_value   jsonb,
  new_value   jsonb,
  reason      text,
  result      text not null default 'ok',
  created_at  timestamptz not null default now()
);

create or replace function public.audit_log_immutable() returns trigger
language plpgsql as $$
begin
  raise exception 'audit_log_is_immutable';
end $$;

drop trigger if exists audit_log_no_change on public.audit_log;
create trigger audit_log_no_change before update or delete on public.audit_log
  for each row execute function public.audit_log_immutable();

-- ---------- Версии конфигурации (основа системы публикации) ----------
create table if not exists public.config_versions (
  id         bigint generated always as identity primary key,
  kind       text not null,                       -- fish, shop, economy ...
  status     text not null default 'draft'
             check (status in ('draft','review','ready','published','archived')),
  data       jsonb not null default '{}'::jsonb,
  created_by uuid,
  created_at timestamptz not null default now()
);

-- ---------- Закрываем прямой доступ: всё только через функции ниже ----------
alter table public.admin_roles     enable row level security;
alter table public.admin_users     enable row level security;
alter table public.audit_log       enable row level security;
alter table public.config_versions enable row level security;
alter table public.schema_migrations enable row level security;
revoke all on public.admin_roles, public.admin_users, public.audit_log,
              public.config_versions, public.schema_migrations from anon, authenticated;
-- политик нет => прямой доступ с клиента запрещён

-- ---------- Проверка прав ----------
create or replace function public.has_perm(p text) returns boolean
language sql security definer set search_path = public stable as $$
  select exists (
    select 1 from public.admin_users u
    join public.admin_roles r on r.role = u.role
    where u.user_id = auth.uid() and ('*' = any(r.permissions) or p = any(r.permissions))
  );
$$;

-- Запись в журнал (внутренняя функция)
create or replace function public.audit_write(p_action text, p_type text, p_id text,
  p_old jsonb, p_new jsonb, p_reason text, p_result text default 'ok') returns void
language plpgsql security definer set search_path = public as $$
begin
  insert into public.audit_log (admin_id, admin_email, action, object_type, object_id,
                                old_value, new_value, reason, result)
  values (auth.uid(), (select email from auth.users where id = auth.uid()),
          p_action, p_type, p_id, p_old, p_new, p_reason, p_result);
end $$;

-- ---------- Кто я ----------
create or replace function public.admin_me() returns jsonb
language sql security definer set search_path = public stable as $$
  select coalesce((
    select jsonb_build_object('role', u.role, 'title', r.title, 'permissions', to_jsonb(r.permissions))
    from public.admin_users u join public.admin_roles r on r.role = u.role
    where u.user_id = auth.uid()), 'null'::jsonb);
$$;

-- ---------- Dashboard (только то, что реально есть в базе) ----------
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
    'db_ok',          true,
    'server_time',    now()
  );
end $$;

-- ---------- Журнал: чтение ----------
create or replace function public.admin_audit_list(p_limit int default 50, p_offset int default 0) returns setof public.audit_log
language plpgsql security definer set search_path = public as $$
begin
  if not public.has_perm('audit.view') then raise exception 'forbidden'; end if;
  return query select * from public.audit_log order by id desc
               limit least(greatest(p_limit,1),200) offset greatest(p_offset,0);
end $$;

-- ---------- Администраторы ----------
create or replace function public.admin_list_admins() returns jsonb
language plpgsql security definer set search_path = public as $$
begin
  if not public.has_perm('admins.manage') then raise exception 'forbidden'; end if;
  return coalesce((select jsonb_agg(jsonb_build_object(
      'user_id', u.user_id, 'email', a.email, 'role', u.role, 'created_at', u.created_at)
      order by u.created_at)
    from public.admin_users u join auth.users a on a.id = u.user_id), '[]'::jsonb);
end $$;

create or replace function public.admin_roles_list() returns jsonb
language plpgsql security definer set search_path = public as $$
begin
  if not public.has_perm('admins.manage') then raise exception 'forbidden'; end if;
  return (select jsonb_agg(jsonb_build_object('role', role, 'title', title)) from public.admin_roles);
end $$;

create or replace function public.admin_set_admin(p_email text, p_role text, p_reason text) returns void
language plpgsql security definer set search_path = public as $$
declare uid uuid; old_role text;
begin
  if not public.has_perm('admins.manage') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  select id into uid from auth.users where lower(email) = lower(trim(p_email));
  if uid is null then raise exception 'user_not_found'; end if;
  if not exists (select 1 from public.admin_roles where role = p_role) then raise exception 'role_not_found'; end if;
  select role into old_role from public.admin_users where user_id = uid;
  if old_role = 'owner' and p_role <> 'owner'
     and (select count(*) from public.admin_users where role = 'owner') <= 1 then
    raise exception 'last_owner';
  end if;
  insert into public.admin_users (user_id, role, created_by) values (uid, p_role, auth.uid())
    on conflict (user_id) do update set role = excluded.role;
  perform public.audit_write('admin.set_role', 'admin', uid::text,
    jsonb_build_object('role', old_role), jsonb_build_object('role', p_role, 'email', p_email), p_reason);
end $$;

create or replace function public.admin_remove_admin(p_user uuid, p_reason text) returns void
language plpgsql security definer set search_path = public as $$
declare old_role text;
begin
  if not public.has_perm('admins.manage') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  select role into old_role from public.admin_users where user_id = p_user;
  if old_role is null then raise exception 'not_admin'; end if;
  if old_role = 'owner' and (select count(*) from public.admin_users where role = 'owner') <= 1 then
    raise exception 'last_owner';
  end if;
  delete from public.admin_users where user_id = p_user;
  perform public.audit_write('admin.remove', 'admin', p_user::text,
    jsonb_build_object('role', old_role), null, p_reason);
end $$;

-- ---------- Права на вызов функций (только вошедшие пользователи; внутри каждой функции своя проверка роли) ----------
revoke execute on function public.has_perm(text), public.audit_write(text,text,text,jsonb,jsonb,text,text),
  public.admin_me(), public.admin_dashboard(), public.admin_audit_list(int,int),
  public.admin_list_admins(), public.admin_roles_list(),
  public.admin_set_admin(text,text,text), public.admin_remove_admin(uuid,text) from public, anon, authenticated;
grant execute on function public.admin_me(), public.admin_dashboard(),
  public.admin_audit_list(int,int), public.admin_list_admins(), public.admin_roles_list(),
  public.admin_set_admin(text,text,text), public.admin_remove_admin(uuid,text) to authenticated;

insert into public.schema_migrations (version) values ('03_admin_core') on conflict do nothing;

-- ---------- ПЕРВЫЙ ВЛАДЕЛЕЦ (сделать вручную, один раз) ----------
-- 1) Supabase → Authentication → Users → Add user: ваш email и пароль (Auto Confirm включить).
-- 2) Вставьте свой email вместо ВАШ_EMAIL и выполните отдельным запросом:
--
-- insert into public.admin_users (user_id, role)
-- select id, 'owner' from auth.users where lower(email) = lower('ВАШ_EMAIL');

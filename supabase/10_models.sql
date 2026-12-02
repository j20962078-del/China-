-- China Fishing — этап 8: 3D-модели (GLB в Supabase Storage), версии, откат, привязка к рыбе и предметам.
-- Выполнить ОДИН раз: Supabase → SQL Editor → New query → вставить всё → Run.
-- Нужны выполненные 01–09.

-- ---------- Хранилище (публичное чтение, запись только через панель) ----------
insert into storage.buckets (id, name, public, file_size_limit, allowed_mime_types)
values ('models', 'models', true, 20971520, array['model/gltf-binary', 'application/octet-stream'])
on conflict (id) do update set public = true, file_size_limit = 20971520,
  allowed_mime_types = array['model/gltf-binary', 'application/octet-stream'];

drop policy if exists models_admin_insert on storage.objects;
create policy models_admin_insert on storage.objects for insert to authenticated
  with check (bucket_id = 'models' and public.has_perm('models.edit') and name ~ '^[a-z0-9_]{2,40}/v[0-9]{1,4}\.glb$');
drop policy if exists models_admin_delete on storage.objects;
create policy models_admin_delete on storage.objects for delete to authenticated
  using (bucket_id = 'models' and public.has_perm('models.edit'));

-- ---------- Каталог моделей ----------
create table if not exists public.models (
  id          text primary key check (id ~ '^[a-z0-9_]{2,40}$'),
  name        text not null check (char_length(name) between 1 and 80),
  category    text not null check (category in ('fish','rod','reel','tackle','bait','boat','clothes','env','other')),
  target_type text not null default 'none' check (target_type in ('none','fish','item')),
  target_id   text,
  current_version int,
  enabled     boolean not null default true,
  scale       real not null default 1 check (scale between 0.01 and 100),
  rot_x real not null default 0, rot_y real not null default 0, rot_z real not null default 0,
  off_x real not null default 0, off_y real not null default 0, off_z real not null default 0,
  notes       text not null default '',
  updated_at  timestamptz not null default now(),
  check ((target_type = 'none') = (target_id is null))
);
create unique index if not exists models_target_uq on public.models(target_type, target_id) where target_type <> 'none';

create table if not exists public.model_versions (
  model_id   text not null references public.models(id) on delete cascade,
  version    int  not null,
  path       text not null,
  size_bytes int  not null check (size_bytes between 1 and 20971520),
  sha256     text not null check (sha256 ~ '^[0-9a-f]{64}$'),
  created_by text,
  created_at timestamptz not null default now(),
  primary key (model_id, version)
);

alter table public.models enable row level security;
alter table public.model_versions enable row level security;
revoke all on public.models, public.model_versions from anon, authenticated;

update public.admin_roles r set permissions = (
  select array(select distinct x from unnest(r.permissions || v.perms) as x)
) from (values
  ('main_admin',      array['models.view','models.edit']),
  ('admin',           array['models.view','models.edit']),
  ('content_manager', array['models.view','models.edit'])
) as v(role, perms) where r.role = v.role;

-- ---------- Проверка привязки ----------
create or replace function public._model_target_ok(t text, i text) returns boolean
language plpgsql security definer set search_path = public as $$
begin
  if t = 'none' then return i is null; end if;
  if i is null then return false; end if;
  if t = 'fish' then return exists (select 1 from public.fish where id = i); end if;
  if t = 'item' then return exists (select 1 from public.shop_items where id = i); end if;
  return false;
end $$;

-- =====================================================================
-- ДЛЯ ИГРЫ
-- =====================================================================
create or replace function public.game_models_catalog() returns jsonb
language sql security definer set search_path = public stable as $$
  select jsonb_build_object('models', coalesce((select jsonb_agg(jsonb_build_object(
      'id', m.id, 'type', m.target_type, 'target', m.target_id, 'version', v.version, 'path', v.path, 'sha256', v.sha256,
      'size', v.size_bytes, 'scale', m.scale, 'rot_x', m.rot_x, 'rot_y', m.rot_y, 'rot_z', m.rot_z,
      'off_x', m.off_x, 'off_y', m.off_y, 'off_z', m.off_z) order by m.id)
    from public.models m join public.model_versions v on v.model_id = m.id and v.version = m.current_version
    where m.enabled and m.target_type <> 'none'), '[]'::jsonb));
$$;

-- =====================================================================
-- ДЛЯ ПАНЕЛИ
-- =====================================================================
create or replace function public.admin_models_list() returns jsonb
language plpgsql security definer set search_path = public as $$
begin
  if not public.has_perm('models.view') then raise exception 'forbidden'; end if;
  return coalesce((select jsonb_agg(to_jsonb(m) || jsonb_build_object('versions', coalesce((
      select jsonb_agg(to_jsonb(v) order by v.version desc) from public.model_versions v where v.model_id = m.id), '[]'::jsonb))
      order by m.category, m.id) from public.models m), '[]'::jsonb);
end $$;

create or replace function public.admin_model_next_version(p_id text) returns int
language plpgsql security definer set search_path = public as $$
begin
  if not public.has_perm('models.edit') then raise exception 'forbidden'; end if;
  return coalesce((select max(version) from public.model_versions where model_id = p_id), 0) + 1;
end $$;

-- Регистрирует загруженный файл: новая модель (p_data с name/category/target_*) или новая версия существующей.
create or replace function public.admin_model_register(p_id text, p_data jsonb, p_version int, p_size int, p_sha256 text, p_reason text) returns void
language plpgsql security definer set search_path = public as $$
declare m public.models; is_new boolean; nv int; tt text; ti text;
begin
  if not public.has_perm('models.edit') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  if p_id !~ '^[a-z0-9_]{2,40}$' then raise exception 'bad_model_id'; end if;
  if p_size is null or p_size < 1 or p_size > 20971520 then raise exception 'bad_model_size'; end if;
  if p_sha256 is null or p_sha256 !~ '^[0-9a-f]{64}$' then raise exception 'bad_model_hash'; end if;
  select * into m from public.models where id = p_id;
  is_new := m.id is null;
  nv := coalesce((select max(version) from public.model_versions where model_id = p_id), 0) + 1;
  if p_version <> nv then raise exception 'version_mismatch'; end if;
  if is_new then
    tt := coalesce(p_data->>'target_type', 'none'); ti := nullif(trim(coalesce(p_data->>'target_id','')), '');
    if not public._model_target_ok(tt, ti) then raise exception 'bad_target'; end if;
    insert into public.models (id, name, category, target_type, target_id)
      values (p_id, coalesce(nullif(trim(p_data->>'name'),''), p_id), coalesce(p_data->>'category', 'other'), tt, ti);
  end if;
  insert into public.model_versions (model_id, version, path, size_bytes, sha256, created_by)
    values (p_id, nv, p_id || '/v' || nv || '.glb', p_size, p_sha256, (select email from auth.users where id = auth.uid()));
  update public.models set current_version = nv, updated_at = now() where id = p_id;
  perform public.audit_write(case when is_new then 'model.create' else 'model.version' end, 'model', p_id,
    case when is_new then null else jsonb_build_object('version', m.current_version) end,
    jsonb_build_object('version', nv, 'size', p_size, 'sha256', p_sha256), p_reason);
end $$;

create or replace function public.admin_model_save(p_id text, p_data jsonb, p_reason text) returns void
language plpgsql security definer set search_path = public as $$
declare o public.models; n public.models;
begin
  if not public.has_perm('models.edit') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  select * into o from public.models where id = p_id;
  if o.id is null then raise exception 'model_not_found'; end if;
  n := o;
  n.name := coalesce(nullif(trim(p_data->>'name'),''), o.name);
  n.category := coalesce(p_data->>'category', o.category);
  if p_data ? 'target_type' then n.target_type := p_data->>'target_type'; n.target_id := nullif(trim(coalesce(p_data->>'target_id','')), ''); end if;
  n.enabled := coalesce((p_data->>'enabled')::boolean, o.enabled);
  n.scale := coalesce((p_data->>'scale')::real, o.scale);
  n.rot_x := coalesce((p_data->>'rot_x')::real, o.rot_x); n.rot_y := coalesce((p_data->>'rot_y')::real, o.rot_y); n.rot_z := coalesce((p_data->>'rot_z')::real, o.rot_z);
  n.off_x := coalesce((p_data->>'off_x')::real, o.off_x); n.off_y := coalesce((p_data->>'off_y')::real, o.off_y); n.off_z := coalesce((p_data->>'off_z')::real, o.off_z);
  n.notes := coalesce(p_data->>'notes', o.notes);
  if n.scale not between 0.01 and 100 then raise exception 'bad_scale'; end if;
  if not public._model_target_ok(n.target_type, n.target_id) then raise exception 'bad_target'; end if;
  if to_jsonb(n) - 'updated_at' = to_jsonb(o) - 'updated_at' then raise exception 'nothing_changed'; end if;
  update public.models set name = n.name, category = n.category, target_type = n.target_type, target_id = n.target_id, enabled = n.enabled,
    scale = n.scale, rot_x = n.rot_x, rot_y = n.rot_y, rot_z = n.rot_z, off_x = n.off_x, off_y = n.off_y, off_z = n.off_z,
    notes = n.notes, updated_at = now() where id = p_id;
  perform public.audit_write('model.save', 'model', p_id, to_jsonb(o) - 'updated_at', to_jsonb(n) - 'updated_at', p_reason);
end $$;

create or replace function public.admin_model_rollback(p_id text, p_version int, p_reason text) returns void
language plpgsql security definer set search_path = public as $$
declare o public.models;
begin
  if not public.has_perm('models.edit') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  select * into o from public.models where id = p_id;
  if o.id is null then raise exception 'model_not_found'; end if;
  if not exists (select 1 from public.model_versions where model_id = p_id and version = p_version) then raise exception 'version_not_found'; end if;
  if o.current_version = p_version then raise exception 'nothing_changed'; end if;
  update public.models set current_version = p_version, updated_at = now() where id = p_id;
  perform public.audit_write('model.rollback', 'model', p_id, jsonb_build_object('version', o.current_version), jsonb_build_object('version', p_version), p_reason);
end $$;

-- Возвращает пути файлов — панель сама удалит их из хранилища
create or replace function public.admin_model_delete(p_id text, p_reason text) returns jsonb
language plpgsql security definer set search_path = public as $$
declare o public.models; paths jsonb;
begin
  if not public.has_perm('models.edit') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  select * into o from public.models where id = p_id;
  if o.id is null then raise exception 'model_not_found'; end if;
  select coalesce(jsonb_agg(path), '[]'::jsonb) into paths from public.model_versions where model_id = p_id;
  delete from public.models where id = p_id;
  perform public.audit_write('model.delete', 'model', p_id, to_jsonb(o) - 'updated_at', null, p_reason);
  return paths;
end $$;

create or replace function public.admin_model_history(p_id text) returns jsonb
language plpgsql security definer set search_path = public as $$
begin
  if not public.has_perm('models.view') then raise exception 'forbidden'; end if;
  return coalesce((select jsonb_agg(row_to_json(t)) from (
    select created_at, admin_email, action, old_value, new_value, reason
    from public.audit_log where object_type = 'model' and object_id = p_id order by id desc limit 50) t), '[]'::jsonb);
end $$;

revoke execute on function public.game_models_catalog(), public.admin_models_list(), public.admin_model_next_version(text),
  public.admin_model_register(text,jsonb,int,int,text,text), public.admin_model_save(text,jsonb,text),
  public.admin_model_rollback(text,int,text), public.admin_model_delete(text,text), public.admin_model_history(text),
  public._model_target_ok(text,text) from public, anon, authenticated;
grant execute on function public.game_models_catalog() to anon, authenticated;
grant execute on function public.admin_models_list(), public.admin_model_next_version(text),
  public.admin_model_register(text,jsonb,int,int,text,text), public.admin_model_save(text,jsonb,text),
  public.admin_model_rollback(text,int,text), public.admin_model_delete(text,text), public.admin_model_history(text) to authenticated;

insert into public.schema_migrations (version) values ('10_models') on conflict do nothing;

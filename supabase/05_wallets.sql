-- China Fishing — этап 2b: серверная валюта (серебро и золото).
-- Выполнить ОДИН раз: Supabase → SQL Editor → New query → вставить всё → Run.
-- Нужны выполненные 01–04.

-- ---------- Кошельки ----------
create table if not exists public.wallets (
  user_id    uuid primary key references auth.users(id) on delete cascade,
  silver     bigint not null default 0 check (silver between 0 and 2000000000),
  gold       bigint not null default 0 check (gold   between 0 and 2000000000),
  updated_at timestamptz not null default now()
);

-- ---------- Журнал операций с валютой (нельзя изменить или удалить) ----------
create table if not exists public.wallet_ledger (
  id           bigint generated always as identity primary key,
  op_id        uuid not null default gen_random_uuid(),
  user_id      uuid not null references auth.users(id) on delete cascade,
  source       text not null check (source in ('admin','game','seed')),
  admin_id     uuid,
  delta_silver bigint not null default 0,
  delta_gold   bigint not null default 0,
  silver_after bigint not null,
  gold_after   bigint not null,
  reason       text,
  created_at   timestamptz not null default now()
);
create index if not exists wallet_ledger_user on public.wallet_ledger (user_id, id desc);

drop trigger if exists wallet_ledger_no_change on public.wallet_ledger;
create trigger wallet_ledger_no_change before update or delete on public.wallet_ledger
  for each row execute function public.audit_log_immutable();

-- Клиент не имеет прямого доступа: только через функции
alter table public.wallets       enable row level security;
alter table public.wallet_ledger enable row level security;
revoke all on public.wallets, public.wallet_ledger from anon, authenticated;

-- ---------- Права ----------
update public.admin_roles r set permissions = (
  select array(select distinct x from unnest(r.permissions || v.perms) as x)
) from (values
  ('main_admin',      array['economy.currency']),
  ('economy_manager', array['economy.currency','players.view'])
) as v(role, perms) where r.role = v.role;

-- =====================================================================
-- ФУНКЦИИ ДЛЯ ИГРЫ (вызывает вошедший игрок, меняет только свой кошелёк)
-- =====================================================================

-- Баланс. seeded=false означает: игра ещё не передавала свой старый баланс.
create or replace function public.wallet_get() returns jsonb
language sql security definer set search_path = public stable as $$
  select coalesce((select jsonb_build_object('silver', w.silver, 'gold', w.gold, 'seeded', true)
                   from public.wallets w where w.user_id = auth.uid()),
                  jsonb_build_object('silver', 0, 'gold', 0, 'seeded', false));
$$;

-- Однократный перенос баланса из старого локального сохранения (доверие при первом входе).
create or replace function public.wallet_seed(p_silver bigint, p_gold bigint) returns jsonb
language plpgsql security definer set search_path = public as $$
declare s bigint := least(greatest(coalesce(p_silver,0),0), 2000000000);
        g bigint := least(greatest(coalesce(p_gold,0),0),   2000000000);
begin
  if auth.uid() is null then raise exception 'forbidden'; end if;
  insert into public.wallets (user_id, silver, gold) values (auth.uid(), s, g) on conflict do nothing;
  if found then
    insert into public.wallet_ledger (user_id, source, delta_silver, delta_gold, silver_after, gold_after, reason)
    values (auth.uid(), 'seed', s, g, s, g, 'перенос из локального сохранения');
  end if;
  return public.wallet_get();
end $$;

-- Списание обеих валют сразу или ничего.
create or replace function public.wallet_spend(p_silver bigint, p_gold bigint, p_reason text) returns jsonb
language plpgsql security definer set search_path = public as $$
declare w public.wallets;
begin
  if auth.uid() is null then raise exception 'forbidden'; end if;
  if coalesce(p_silver,0) < 0 or coalesce(p_gold,0) < 0 or (coalesce(p_silver,0) = 0 and coalesce(p_gold,0) = 0) then
    raise exception 'bad_amount';
  end if;
  select * into w from public.wallets where user_id = auth.uid() for update;
  if not found then raise exception 'wallet_not_initialized'; end if;
  if exists (select 1 from public.profiles p where p.id = auth.uid() and public.is_banned(p)) then
    raise exception 'account_banned';
  end if;
  if w.silver < coalesce(p_silver,0) or w.gold < coalesce(p_gold,0) then raise exception 'insufficient_funds'; end if;
  update public.wallets set silver = silver - coalesce(p_silver,0), gold = gold - coalesce(p_gold,0), updated_at = now()
    where user_id = auth.uid() returning * into w;
  insert into public.wallet_ledger (user_id, source, delta_silver, delta_gold, silver_after, gold_after, reason)
    values (auth.uid(), 'game', -coalesce(p_silver,0), -coalesce(p_gold,0), w.silver, w.gold, left(coalesce(p_reason,''),100));
  return jsonb_build_object('silver', w.silver, 'gold', w.gold);
end $$;

-- Начисление (продажа рыбы, кафе). ВРЕМЕННО доверяет сумме от клиента: безопасно станет,
-- когда цену рыбы начнёт считать сервер (этап 4). Верхний предел за одну операцию — ниже.
create or replace function public.wallet_earn(p_silver bigint, p_reason text) returns jsonb
language plpgsql security definer set search_path = public as $$
declare w public.wallets;
        max_per_op constant bigint := 5000000;   -- временный предел, подберём по реальной экономике
begin
  if auth.uid() is null then raise exception 'forbidden'; end if;
  if coalesce(p_silver,0) <= 0 or p_silver > max_per_op then raise exception 'bad_amount'; end if;
  select * into w from public.wallets where user_id = auth.uid() for update;
  if not found then raise exception 'wallet_not_initialized'; end if;
  if exists (select 1 from public.profiles p where p.id = auth.uid() and public.is_banned(p)) then
    raise exception 'account_banned';
  end if;
  update public.wallets set silver = least(silver + p_silver, 2000000000), updated_at = now()
    where user_id = auth.uid() returning * into w;
  insert into public.wallet_ledger (user_id, source, delta_silver, silver_after, gold_after, reason)
    values (auth.uid(), 'game', p_silver, w.silver, w.gold, left(coalesce(p_reason,''),100));
  return jsonb_build_object('silver', w.silver, 'gold', w.gold);
end $$;

-- =====================================================================
-- ФУНКЦИИ ДЛЯ АДМИН-ПАНЕЛИ
-- =====================================================================

create or replace function public.admin_wallet_get(p_id uuid) returns jsonb
language plpgsql security definer set search_path = public as $$
declare w public.wallets;
begin
  if not public.has_perm('players.view') then raise exception 'forbidden'; end if;
  select * into w from public.wallets where user_id = p_id;
  return jsonb_build_object(
    'initialized', found,
    'silver', coalesce(w.silver,0), 'gold', coalesce(w.gold,0),
    'ledger', coalesce((select jsonb_agg(row_to_json(l)) from (
        select id, op_id, source, delta_silver, delta_gold, silver_after, gold_after, reason, created_at,
               (select email from auth.users where id = admin_id) as admin_email
        from public.wallet_ledger where user_id = p_id order by id desc limit 30) l), '[]'::jsonb));
end $$;

-- p_mode: 'add' (выдать), 'take' (забрать), 'set' (установить баланс)
create or replace function public.admin_wallet_adjust(p_id uuid, p_mode text, p_silver bigint, p_gold bigint, p_reason text) returns jsonb
language plpgsql security definer set search_path = public as $$
declare w public.wallets; ns bigint; ng bigint; pno bigint;
        s bigint := coalesce(p_silver,0); g bigint := coalesce(p_gold,0);
begin
  if not public.has_perm('economy.currency') then raise exception 'forbidden'; end if;
  if coalesce(trim(p_reason),'') = '' then raise exception 'reason_required'; end if;
  if p_mode not in ('add','take','set') then raise exception 'bad_mode'; end if;
  if s < 0 or g < 0 or s > 2000000000 or g > 2000000000 then raise exception 'bad_amount'; end if;
  if p_mode <> 'set' and s = 0 and g = 0 then raise exception 'bad_amount'; end if;
  select player_no into pno from public.profiles where id = p_id;
  if pno is null then raise exception 'player_not_found'; end if;
  select * into w from public.wallets where user_id = p_id for update;
  if not found then raise exception 'wallet_not_initialized'; end if;

  if p_mode = 'add'  then ns := least(w.silver + s, 2000000000); ng := least(w.gold + g, 2000000000); end if;
  if p_mode = 'take' then
    if w.silver < s or w.gold < g then raise exception 'insufficient_funds'; end if;
    ns := w.silver - s; ng := w.gold - g;
  end if;
  if p_mode = 'set'  then ns := s; ng := g; end if;

  update public.wallets set silver = ns, gold = ng, updated_at = now() where user_id = p_id;
  insert into public.wallet_ledger (user_id, source, admin_id, delta_silver, delta_gold, silver_after, gold_after, reason)
    values (p_id, 'admin', auth.uid(), ns - w.silver, ng - w.gold, ns, ng, p_reason);
  perform public.audit_write('wallet.' || p_mode, 'player', pno::text,
    jsonb_build_object('silver', w.silver, 'gold', w.gold),
    jsonb_build_object('silver', ns, 'gold', ng), p_reason);
  return jsonb_build_object('silver', ns, 'gold', ng);
end $$;

-- ---------- Права на вызов ----------
revoke execute on function public.wallet_get(), public.wallet_seed(bigint,bigint),
  public.wallet_spend(bigint,bigint,text), public.wallet_earn(bigint,text),
  public.admin_wallet_get(uuid), public.admin_wallet_adjust(uuid,text,bigint,bigint,text)
  from public, anon, authenticated;
grant execute on function public.wallet_get(), public.wallet_seed(bigint,bigint),
  public.wallet_spend(bigint,bigint,text), public.wallet_earn(bigint,text),
  public.admin_wallet_get(uuid), public.admin_wallet_adjust(uuid,text,bigint,bigint,text)
  to authenticated;

insert into public.schema_migrations (version) values ('05_wallets') on conflict do nothing;

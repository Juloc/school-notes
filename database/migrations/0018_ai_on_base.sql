-- The AI goes only through the base's HubAi (AI-01, docs/BASE-MOVE.md step 9): its settings are the base's, so the values this app kept move over once.
-- The old counters and settings are deleted for good (the owner's answer): after the values are copied, ai_usage, ai_usage_person and ai_settings are dropped at the end.
-- The base counts calls itself (ai_calls); the old counts are not carried over.
--  - Every person gets ai.enabled: true, unless she had switched the AI off (notes.ai_enabled = false); the old key is deleted. Before, the AI was on unless switched
--    off; the base's switch is off unless switched on, so this keeps what each person had. A person made later is not given it here (she switches it on herself).
--  - ai_settings.person_limit -> ai.daily_calls of every person (1 to 100); daily_limit -> the instance's ai.daily_calls_cap (1 to 1000); model -> ai.model only when it
--    is "default" or "provider/model" (the hub takes nothing else); effort -> ai.effort, "low" when none was set (what the hub client always sent).
--    Values the base already holds are kept (on conflict do nothing).
-- The base's tables exist only after the base migrated (it does at the start, first); a bare test database has none, and then there is nothing to move.
do $$
begin
    if to_regclass('users') is not null and to_regclass('user_settings') is not null then
        insert into user_settings (user_id, key, value)
        select u.id, 'ai.enabled', case when exists (select 1 from user_settings s where s.user_id = u.id and s.key = 'notes.ai_enabled' and s.value = 'false'::jsonb)
                                        then 'false'::jsonb else 'true'::jsonb end
        from users u
        on conflict (user_id, key) do nothing;

        delete from user_settings where key = 'notes.ai_enabled';

        insert into user_settings (user_id, key, value)
        select u.id, 'ai.daily_calls', to_jsonb(least(100, greatest(1, s.value::int)))
        from users u cross join ai_settings s
        where s.key = 'person_limit' and s.value ~ '^[0-9]{1,6}$'
        on conflict (user_id, key) do nothing;
    end if;

    if to_regclass('instance_settings') is not null then
        insert into instance_settings (key, value)
        select 'ai.daily_calls_cap', to_jsonb(least(1000, greatest(1, s.value::int)))
        from ai_settings s where s.key = 'daily_limit' and s.value ~ '^[0-9]{1,6}$'
        on conflict (key) do nothing;

        insert into instance_settings (key, value)
        select 'ai.model', to_jsonb(s.value)
        from ai_settings s where s.key = 'model' and s.value ~ '^(default|[A-Za-z0-9._-]{1,40}/[A-Za-z0-9._:-]{1,80})$'
        on conflict (key) do nothing;

        insert into instance_settings (key, value)
        select 'ai.effort', to_jsonb(coalesce((select s.value from ai_settings s where s.key = 'effort' and s.value in ('minimal', 'low', 'medium', 'high', 'xhigh')), 'low'))
        on conflict (key) do nothing;
    end if;
end;
$$;

drop table if exists ai_usage;
drop table if exists ai_usage_person;
drop table if exists ai_settings;

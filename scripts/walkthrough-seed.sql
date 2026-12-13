-- Made-up notebooks for the walkthrough and the pictures (nothing real): five subjects, nine notebooks, a few pages with handwriting and a stroke or two.
-- The walkthrough runs this with psql once the test account exists; the person is the first one of the table.
do $$
declare
    me uuid := (select id from users order by created_at limit 1);
    n bigint := (select coalesce(max(seq), 0) from entities);
    subjects text[][] := array[['Mathe','#0a84ff'],['Deutsch','#30b0c7'],['Pädagogik','#34c759'],['Praxis','#ff2d55'],['Musik','#af52de']];
    books text[][] := array[
        ['Mathe – Bruchrechnung','0','#f2c78b','#e0a95a'],['Mathe – Geometrie','0','#f2c78b','#e0a95a'],['Mathe – Prozente','0','#f2d9a0','#e0a95a'],
        ['Deutsch – Märchen','1','#a9c7e8','#6f9fd0'],['Deutsch – Aufsatz','1','#a9c7e8','#6f9fd0'],
        ['Pädagogik','2','#c3e0b5','#7fbf6a'],['Praxisbericht','3','#e8b4c8','#c9708f'],['Lieder','4','#d7c3f0','#a98ad8'],['Loses Heft','-1','#d9d9de','#b0b0b8']];
    i int; j int; sid uuid; nid uuid; pid uuid;
    sub_ids uuid[] := array[]::uuid[];
begin
    for i in 1..5 loop
        sid := gen_random_uuid(); sub_ids := sub_ids || sid; n := n + 1;
        insert into entities (kind, id, parent_id, payload, deleted, seq, owner_id)
        values ('subject', sid, null, jsonb_build_object('name', subjects[i][1], 'color', subjects[i][2], 'symbol', 'book', 'sort', i), false, n, me);
    end loop;
    for i in 1..9 loop
        nid := gen_random_uuid(); n := n + 1;
        insert into entities (kind, id, parent_id, payload, deleted, seq, owner_id)
        values ('notebook', nid, case when books[i][2]::int >= 0 then sub_ids[books[i][2]::int + 1] else null end,
                jsonb_build_object('title', books[i][1], 'type', 'pages', 'template', 'ruled', 'createdAt', (now() - (i || ' days')::interval)::text,
                                   'cover', jsonb_build_object('style', 'gradient', 'colorA', books[i][3], 'colorB', books[i][4])), false, n, me);
        for j in 1..(2 + i) loop
            pid := gen_random_uuid(); n := n + 1;
            insert into entities (kind, id, parent_id, payload, deleted, seq, owner_id)
            values ('page', pid, nid, jsonb_build_object('sort', lpad(j::text, 4, '0'), 'recognizedText', 'Bruchrechnung Seite ' || j || ': Zähler und Nenner, gleichnamig machen'), false, n, me);
            n := n + 1;
            insert into entities (kind, id, parent_id, payload, deleted, seq, owner_id)
            values ('stroke', gen_random_uuid(), pid, jsonb_build_object('tool', 'pen', 'color', '#1d3a8a', 'width', 2.5,
                    'points', jsonb_build_array(jsonb_build_object('x', 60, 'y', 80 + j * 6), jsonb_build_object('x', 250, 'y', 120 + j * 9), jsonb_build_object('x', 420, 'y', 90))), false, n, me);
        end loop;
    end loop;
end $$;

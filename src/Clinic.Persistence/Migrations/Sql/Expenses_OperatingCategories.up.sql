-- Owner decision 2026-11-01 (overrides the earlier 11-category list and its Sales restriction): the clinic records its real operating
-- costs. 25 broad categories — the purchased item / service itself is the expense's description — every one recordable by Sales /
-- Reception (the permission keys are unchanged); «أخرى» covers anything unforeseen.
-- History is preserved: the four earlier categories with exactly the same name keep their rows (and their expenses); the seven earlier
-- names that are not in the new list are retired (inactive, not Sales-recordable) — never renamed, never deleted — so every earlier
-- expense still reads under its original category.

UPDATE expenses.expense_categories
   SET is_active = false, sales_can_record = false, sort_order = 100 + sort_order
 WHERE id IN ('0192f000-0000-7000-8000-000000000004',  -- إنترنت
              '0192f000-0000-7000-8000-000000000005',  -- صيانة
              '0192f000-0000-7000-8000-000000000007',  -- أدوات مكتبية
              '0192f000-0000-7000-8000-000000000008',  -- خامات / مستلزمات طبية
              '0192f000-0000-7000-8000-000000000009',  -- تسويق
              '0192f000-0000-7000-8000-00000000000a',  -- مواصلات
              '0192f000-0000-7000-8000-00000000000b'); -- نثريات / متفرقات

UPDATE expenses.expense_categories c
   SET is_active = true, sales_can_record = true, sort_order = v.sort_order
  FROM (VALUES ('0192f000-0000-7000-8000-000000000006'::uuid, 14),  -- نظافة
               ('0192f000-0000-7000-8000-000000000002'::uuid, 16),  -- كهرباء
               ('0192f000-0000-7000-8000-000000000001'::uuid, 17),  -- مياه
               ('0192f000-0000-7000-8000-000000000003'::uuid, 19))  -- إيجار
       AS v (id, sort_order)
 WHERE c.id = v.id;

INSERT INTO expenses.expense_categories (id, name, is_active, sales_can_record, sort_order) VALUES
    ('0192f000-0000-7000-8000-000000000101', 'مستلزمات طبية', true, true, 1),
    ('0192f000-0000-7000-8000-000000000102', 'أدوية', true, true, 2),
    ('0192f000-0000-7000-8000-000000000103', 'مسكنات', true, true, 3),
    ('0192f000-0000-7000-8000-000000000104', 'مواد حشو', true, true, 4),
    ('0192f000-0000-7000-8000-000000000105', 'مواد تعقيم ومكافحة العدوى', true, true, 5),
    ('0192f000-0000-7000-8000-000000000106', 'مستلزمات جراحية', true, true, 6),
    ('0192f000-0000-7000-8000-000000000107', 'مستلزمات تركيبات وطبعات', true, true, 7),
    ('0192f000-0000-7000-8000-000000000108', 'مستلزمات تقويم', true, true, 8),
    ('0192f000-0000-7000-8000-000000000109', 'مستلزمات أشعة', true, true, 9),
    ('0192f000-0000-7000-8000-00000000010a', 'غاز', true, true, 10),
    ('0192f000-0000-7000-8000-00000000010b', 'معدات وأجهزة', true, true, 11),
    ('0192f000-0000-7000-8000-00000000010c', 'صيانة وإصلاح', true, true, 12),
    ('0192f000-0000-7000-8000-00000000010d', 'قطع غيار', true, true, 13),
    ('0192f000-0000-7000-8000-00000000010f', 'أدوات مكتبية ومطبوعات', true, true, 15),
    ('0192f000-0000-7000-8000-000000000112', 'إنترنت واتصالات', true, true, 18),
    ('0192f000-0000-7000-8000-000000000114', 'نقل وشحن', true, true, 20),
    ('0192f000-0000-7000-8000-000000000115', 'تسويق وإعلانات', true, true, 21),
    ('0192f000-0000-7000-8000-000000000116', 'ضيافة ومشروبات', true, true, 22),
    ('0192f000-0000-7000-8000-000000000117', 'خدمات خارجية', true, true, 23),
    ('0192f000-0000-7000-8000-000000000118', 'مصروفات إدارية', true, true, 24),
    ('0192f000-0000-7000-8000-000000000119', 'أخرى', true, true, 25);

namespace Clinic.PatientImport;

/// <summary>A patient the import will register: one person, possibly seen on many days.</summary>
internal sealed record Candidate(Guid Key, string FullName, string? Phone, string Basis, IReadOnlyList<SourceRef> Rows);

/// <summary>Rows held back for a person to decide (never imported automatically, never deleted).</summary>
internal sealed record ReviewItem(string Reason, IReadOnlyList<string> Names, IReadOnlyList<string> Phones, IReadOnlyList<SourceRef> Rows);

internal sealed record ImportPlan(int SourceRows, IReadOnlyList<Candidate> Candidates, IReadOnlyList<ReviewItem> Review, IReadOnlyList<ReviewItem> Rejected)
{
    public static class Reasons
    {
        public const string NoName = "no-name";
        public const string DivergentNames = "same-phone-divergent-names";
        public const string NearlyIdenticalNames = "same-phone-nearly-identical-names";
        public const string SameFullNameOtherPhones = "same-full-name-different-phones";
        public const string PhoneTypo = "same-name-phones-one-digit-apart";
        public const string InvalidPhone = "invalid-phone";
        public const string NoPhoneNameSeenWithPhone = "no-phone-name-also-with-phone";
        public const string NoPhoneRepeated = "no-phone-same-name-several-rows";
        public const string NoPhoneOneWord = "no-phone-one-word-name";
    }

    public static class Bases
    {
        public const string NameAndPhone = "name+phone";
        public const string NameVariantsSamePhone = "name-variants-same-phone";
        public const string UniqueNameNoPhone = "unique-name-no-phone";
    }
}

/// <summary>
/// Decides, conservatively, who is one person (Owner rules: never merge on a shared name alone or a shared phone alone; uncertain
/// identities go to the review list, nothing is silently dropped):
/// <list type="bullet">
/// <item>Same canonical phone and same name (after normalisation) → one patient (repeat visits).</item>
/// <item>Same phone, one name is the other plus more words, in a single chain («محمد احمد» → «محمد احمد علي») → one patient, the
/// fuller name. Two different extensions of the same short name → review.</item>
/// <item>Same phone, names that differ by a spelling slip (edit distance ≤ 2) → review. Clearly different names → separate patients
/// (family members sharing a phone).</item>
/// <item>The same name with different phones: a full name (3+ words) → review; phones one digit apart → review; otherwise separate
/// patients (a common short name).</item>
/// <item>An invalid phone → review. No phone: the name also appears with a phone → review; a one-word name or the same name on
/// several rows → review; otherwise one patient without a phone.</item>
/// <item>No name → rejected (kept in the rejected list with its row).</item>
/// </list>
/// </summary>
internal static class Planner
{
    private sealed record Row(SourceRow Source, string NameKey, PhoneValue Phone);

    private sealed class Cluster(string phone, string head)
    {
        public string Phone { get; } = phone;
        public string Head { get; set; } = head;
        public List<Row> Rows { get; } = [];
    }

    public static ImportPlan Plan(IReadOnlyList<SourceRow> source)
    {
        var rejected = new List<ReviewItem>();
        var review = new List<ReviewItem>();
        var candidates = new List<Candidate>();
        var rows = new List<Row>();
        foreach (var s in source)
        {
            if (s.Name is null || Identity.NameKey(s.Name).Length == 0)
            {
                rejected.Add(new ReviewItem(ImportPlan.Reasons.NoName, [], s.Phone is null ? [] : [s.Phone], [s.Ref]));
                continue;
            }

            rows.Add(new Row(s, Identity.NameKey(s.Name), Identity.Phone(s.Phone)));
        }

        // ——— valid phones: one cluster per (phone, name) after merging name extensions ———
        var clusters = new List<Cluster>();
        foreach (var byPhone in rows.Where(r => r.Phone.IsValid).GroupBy(r => r.Phone.Canonical!).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var byName = byPhone.GroupBy(r => r.NameKey).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
            var keys = byName.Keys.OrderBy(Identity.Words).ThenBy(k => k, StringComparer.Ordinal).ToList();
            var ambiguous = new HashSet<string>(StringComparer.Ordinal);
            var mergedInto = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var key in keys)
            {
                var extenders = keys.Where(other => other != key && Identity.ExtendsOrEquals(key, other)).ToList();
                if (extenders.Count == 0)
                {
                    continue;
                }

                var chain = extenders.All(a => extenders.All(b => Identity.ExtendsOrEquals(a, b) || Identity.ExtendsOrEquals(b, a)));
                if (chain)
                {
                    mergedInto[key] = extenders.OrderByDescending(Identity.Words).First();
                }
                else
                {
                    ambiguous.Add(key);
                    ambiguous.UnionWith(extenders);
                }
            }

            var heads = keys.Where(k => !mergedInto.ContainsKey(k) && !ambiguous.Contains(k)).ToList();
            foreach (var (a, b) in heads.SelectMany((a, i) => heads.Skip(i + 1).Select(b => (a, b))))
            {
                if (Identity.NearlyIdentical(a, b))
                {
                    ambiguous.Add(a);
                    ambiguous.Add(b);
                }
            }

            // Anything merged into an ambiguous name is ambiguous too.
            foreach (var (small, big) in mergedInto.ToList())
            {
                if (ambiguous.Contains(Root(big, mergedInto)))
                {
                    ambiguous.Add(small);
                }
            }

            if (ambiguous.Count > 0)
            {
                var held = ambiguous.SelectMany(k => byName[k]).ToList();
                var reason = ambiguous.Any(k => mergedInto.ContainsKey(k) || keys.Any(o => o != k && Identity.ExtendsOrEquals(k, o)))
                    ? ImportPlan.Reasons.DivergentNames : ImportPlan.Reasons.NearlyIdenticalNames;
                review.Add(Item(reason, held));
            }

            foreach (var head in heads.Where(h => !ambiguous.Contains(h)))
            {
                var cluster = new Cluster(byPhone.Key, head);
                cluster.Rows.AddRange(byName[head]);
                foreach (var (small, _) in mergedInto.Where(m => Root(m.Value, mergedInto) == head && !ambiguous.Contains(m.Key)))
                {
                    cluster.Rows.AddRange(byName[small]);
                }

                clusters.Add(cluster);
            }
        }

        // ——— the same name under different phones ———
        var held2 = new HashSet<Cluster>();
        foreach (var sameName in clusters.GroupBy(c => c.Head).Where(g => g.Count() > 1))
        {
            var list = sameName.ToList();
            if (Identity.Words(sameName.Key) >= 3)
            {
                held2.UnionWith(list);
                review.Add(Item(ImportPlan.Reasons.SameFullNameOtherPhones, list.SelectMany(c => c.Rows).ToList()));
                continue;
            }

            var typo = list.Where(a => list.Any(b => !ReferenceEquals(a, b) && Identity.OneDigitApart(a.Phone, b.Phone))).ToList();
            if (typo.Count > 0)
            {
                held2.UnionWith(typo);
                review.Add(Item(ImportPlan.Reasons.PhoneTypo, typo.SelectMany(c => c.Rows).ToList()));
            }
        }

        foreach (var cluster in clusters.Where(c => !held2.Contains(c)))
        {
            var merged = cluster.Rows.Select(r => r.NameKey).Distinct(StringComparer.Ordinal).Count() > 1;
            candidates.Add(new Candidate(Identity.StableKey($"v1|{cluster.Phone}|{cluster.Head}"), DisplayName(cluster.Rows, cluster.Head),
                cluster.Phone, merged ? ImportPlan.Bases.NameVariantsSamePhone : ImportPlan.Bases.NameAndPhone, Refs(cluster.Rows)));
        }

        // ——— invalid phones ———
        foreach (var group in rows.Where(r => !r.Phone.IsValid && !r.Phone.IsMissing).GroupBy(r => (r.NameKey, r.Phone.Digits)))
        {
            review.Add(Item(ImportPlan.Reasons.InvalidPhone, group.ToList()));
        }

        // ——— no phone ———
        var namesWithPhone = rows.Where(r => !r.Phone.IsMissing).Select(r => r.NameKey).ToHashSet(StringComparer.Ordinal);
        foreach (var group in rows.Where(r => r.Phone.IsMissing).GroupBy(r => r.NameKey).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var list = group.ToList();
            if (namesWithPhone.Contains(group.Key))
            {
                review.Add(Item(ImportPlan.Reasons.NoPhoneNameSeenWithPhone, list));
            }
            else if (Identity.Words(group.Key) < 2)
            {
                review.Add(Item(ImportPlan.Reasons.NoPhoneOneWord, list));
            }
            else if (list.Count > 1)
            {
                review.Add(Item(ImportPlan.Reasons.NoPhoneRepeated, list));
            }
            else
            {
                candidates.Add(new Candidate(Identity.StableKey($"v1|none|{group.Key}"), DisplayName(list, group.Key), null,
                    ImportPlan.Bases.UniqueNameNoPhone, Refs(list)));
            }
        }

        return new ImportPlan(source.Count, candidates, review, rejected);
    }

    private static string Root(string key, Dictionary<string, string> mergedInto)
    {
        while (mergedInto.TryGetValue(key, out var next))
        {
            key = next;
        }

        return key;
    }

    /// <summary>The spelling used most often for the chosen name (ties: the longer, then the first seen) — exactly as written.</summary>
    private static string DisplayName(IReadOnlyList<Row> rows, string head) =>
        rows.Where(r => r.NameKey == head).Select(r => Identity.Display(r.Source.Name!))
            .GroupBy(n => n, StringComparer.Ordinal)
            .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key.Length).First().Key;

    private static IReadOnlyList<SourceRef> Refs(IEnumerable<Row> rows) => rows.Select(r => r.Source.Ref).ToList();

    private static ReviewItem Item(string reason, IReadOnlyList<Row> rows) => new(reason,
        rows.Select(r => Identity.Display(r.Source.Name!)).Distinct(StringComparer.Ordinal).ToList(),
        rows.Select(r => r.Phone.Canonical ?? r.Source.Phone ?? string.Empty).Where(p => p.Length > 0).Distinct(StringComparer.Ordinal).ToList(),
        Refs(rows));
}

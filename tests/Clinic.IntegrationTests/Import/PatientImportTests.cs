extern alias patientimport;

using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using Clinic.IntegrationTests.Infrastructure;
using Clinic.IntegrationTests.Platform;
using Microsoft.AspNetCore.Mvc.Testing;
using patientimport::Clinic.PatientImport;
using Xunit;

namespace Clinic.IntegrationTests.Import;

/// <summary>
/// Owner decision 2026-11-29 — the import of the clinic's old daily-sheet workbook, tested on SYNTHETIC workbooks only: Egyptian phone
/// normalisation, the conservative identity rules (never merge on a shared name alone or a shared phone alone; uncertain identities held
/// for review; nothing dropped), the .xlsx reader, and an end-to-end import through the real API that a second run repeats without
/// registering anybody new.
/// </summary>
public sealed class PatientImportTests(ApiFixture fixture)
{
    private static int row;

    private static SourceRow R(string? name, string? phone) =>
        new(new SourceRef("يوم", ++row), null, name, phone, "كشف", "د. س", null, "300", null, null, null, null);

    [Theory]
    [InlineData("1012345678", "01012345678")] // Excel stored the number and dropped the leading 0
    [InlineData("01012345678", "01012345678")]
    [InlineData("+20 101 234 5678", "01012345678")]
    [InlineData("00201012345678", "01012345678")]
    [InlineData("201112345678", "01112345678")]
    [InlineData("٠١٢٢٣٤٥٦٧٨٩", "01223456789")] // Arabic-Indic digits
    [InlineData("015-5123-4567", "01551234567")]
    public void Egyptian_mobiles_are_canonical(string raw, string canonical) => Assert.Equal(canonical, Identity.Phone(raw).Canonical);

    [Theory]
    [InlineData("123456789")]       // too short
    [InlineData("0131234567")]      // not a mobile prefix
    [InlineData("0101234567801012345678")] // two numbers in one cell
    public void Other_numbers_are_kept_as_digits_but_invalid(string raw)
    {
        var phone = Identity.Phone(raw);
        Assert.False(phone.IsValid);
        Assert.False(phone.IsMissing);
    }

    [Fact]
    public void Missing_phones_and_name_matching_keys()
    {
        Assert.True(Identity.Phone(null).IsMissing);
        Assert.True(Identity.Phone("لا يوجد").IsMissing);
        Assert.Equal(Identity.NameKey("احمد عبدالله"), Identity.NameKey("  أحمد   عبد الله "));
        Assert.Equal(Identity.NameKey("فاطمه"), Identity.NameKey("فاطمة"));
        Assert.Equal(Identity.NameKey("مصطفي"), Identity.NameKey("مصطفى"));
        Assert.Equal(Identity.NameKey("منى"), Identity.NameKey("مـــنى"));
        Assert.Equal("أحمد عبد الله", Identity.Display("  أحمد   عبد الله ")); // the stored name keeps its spelling
        Assert.Equal(Identity.StableKey("v1|01012345678|احمد علي"), Identity.StableKey("v1|01012345678|احمد علي"));
        Assert.NotEqual(Identity.StableKey("v1|01012345678|احمد علي"), Identity.StableKey("v1|01012345679|احمد علي"));
    }

    [Fact]
    public void The_planner_merges_only_confident_identities_and_holds_everything_uncertain()
    {
        var source = new List<SourceRow>
        {
            R("محمد علي", "1012345678"), R("محمد علي", "01012345678"),                 // repeat visit (number cell lost its 0) → 1
            R("سارة حسن", "01112345678"), R("سارة حسن محمود", "01112345678"),          // fuller name later → 1, the fuller name
            R("هاني فؤاد", "01212345678"), R("هاني فؤاد سالم", "01212345678"), R("هاني فؤاد عمر", "01212345678"), // two extensions → review
            R("مريم عادل", "01512345678"), R("مريم عادلل", "01512345678"),            // a spelling slip on one phone → review
            R("كريم سامي", "01019999999"), R("منة كريم", "01019999999"),              // family sharing a phone → 2
            R("ياسر محمود حسين", "01011111111"), R("ياسر محمود حسين", "01022222222"),  // same full name, other phones → review
            R("نادر جمال", "01033333333"), R("نادر جمال", "01033333334"),              // phones one digit apart → review
            R("علي حسن", "01044444444"), R("علي حسن", "01155555555"),                  // common short name, unrelated phones → 2
            R("رانيا شوقي", "12345"),                                                  // invalid phone → review
            R("وفاء منير", null),                                                       // unique name, no phone → 1
            R("محمد علي", null),                                                        // no phone, name known with a phone → review
            R("زينب", null),                                                            // one word, no phone → review
            R("حمدي سعد", null), R("حمدي سعد", null),                                   // same name several rows, no phone → review
            R(null, "01066666666"),                                                     // no name → rejected
        };

        var plan = Planner.Plan(source);
        var byName = plan.Candidates.GroupBy(c => c.FullName, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        Assert.Equal(2, byName["محمد علي"].Rows.Count);
        Assert.Equal("01012345678", byName["محمد علي"].Phone);
        Assert.Equal(ImportPlan.Bases.NameVariantsSamePhone, byName["سارة حسن محمود"].Basis);
        Assert.DoesNotContain("سارة حسن", byName.Keys);
        Assert.Equal("01019999999", byName["كريم سامي"].Phone);
        Assert.Equal("01019999999", byName["منة كريم"].Phone);
        Assert.Equal(2, plan.Candidates.Count(c => c.FullName == "علي حسن"));
        Assert.Null(byName["وفاء منير"].Phone);
        Assert.Equal(7, plan.Candidates.Count);

        var reasons = plan.Review.Select(r => r.Reason).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(
        [
            ImportPlan.Reasons.InvalidPhone, ImportPlan.Reasons.NoPhoneNameSeenWithPhone, ImportPlan.Reasons.NoPhoneOneWord,
            ImportPlan.Reasons.NoPhoneRepeated, ImportPlan.Reasons.SameFullNameOtherPhones, ImportPlan.Reasons.PhoneTypo,
            ImportPlan.Reasons.DivergentNames, ImportPlan.Reasons.NearlyIdenticalNames,
        ], reasons);
        Assert.Equal(ImportPlan.Reasons.NoName, Assert.Single(plan.Rejected).Reason);

        // Every source row is accounted for exactly once; the keys are stable from run to run.
        Assert.Equal(source.Count, plan.Candidates.Sum(c => c.Rows.Count) + plan.Review.Sum(r => r.Rows.Count) + plan.Rejected.Count);
        Assert.Equal(source.Count, plan.Candidates.SelectMany(c => c.Rows).Concat(plan.Review.SelectMany(r => r.Rows))
            .Concat(plan.Rejected.SelectMany(r => r.Rows)).Distinct().Count());
        Assert.Equal(plan.Candidates.Select(c => c.Key), Planner.Plan(source).Candidates.Select(c => c.Key));
    }

    [Fact]
    public void The_reader_finds_each_days_table_by_its_header_and_keeps_the_values_as_written()
    {
        var path = Workbook(
            ("السبت 1 نوفمبر", Day(new DateTime(2026, 11, 1), [["منى عادل", 1012345678d, "حشو", "د. سارة", 300d], [null, null, "تنظيف", "د. سارة", 200d], ["الاسم", "NUMBER", "الإجراء", "DR", "CASH"]])),
            ("الأحد 2 نوفمبر", Day(null, [["منى عادل", "010-1234-5678", "كشف", "د. كريم", 150d], [null, null, null, null, null]])));
        try
        {
            var read = DailySheets.Read(XlsxReader.Read(path));
            Assert.Equal(2, read.Sheets);
            Assert.Empty(read.SheetsWithoutHeader);
            Assert.Equal(3, read.Rows.Count); // the repeated header row and the empty line are not rows
            var first = read.Rows[0];
            Assert.Equal(("السبت 1 نوفمبر", 10), (first.Ref.Sheet, first.Ref.Row));
            Assert.Equal(("منى عادل", "1012345678", "حشو", "د. سارة", "300", "2026-11-01"),
                (first.Name, first.Phone, first.Procedure, first.Doctor, first.Cash, first.SheetDate));
            Assert.Null(read.Rows[1].Name);
            Assert.Null(read.Rows[2].SheetDate);

            var plan = Planner.Plan(read.Rows);
            var patient = Assert.Single(plan.Candidates);
            Assert.Equal(("منى عادل", "01012345678", 2), (patient.FullName, patient.Phone, patient.Rows.Count));
            Assert.Single(plan.Rejected);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task The_import_registers_each_planned_patient_once_and_a_second_run_registers_nobody()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var phone = (int n) => "0101" + tag.GetHashCode(StringComparison.Ordinal).ToString("D9", CultureInfo.InvariantCulture)[^3..] + n.ToString("D4", CultureInfo.InvariantCulture);
        var plan = Planner.Plan(
        [
            R($"مستورد أول {tag}", phone(1)), R($"مستورد أول {tag}", phone(1)), R($"مستورد ثان {tag}", phone(2)),
            R($"مستورد بلا هاتف {tag}", null), R($"مستورد محير {tag}", "123"),
        ]);
        Assert.Equal(3, plan.Candidates.Count);
        var manifest = Outputs.ToManifest(plan, "synthetic.xlsx", new string('0', 64));

        using var http = fixture.Factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        // A Manager account of its own: the import never signs in as the shared set-up Manager other tests keep a session for.
        using (var setup = await fixture.ManagerAsync())
        {
            await fixture.CreateManagerAccountAsync(setup, $"import.manager.{tag}");
        }

        var importer = new ApiImporter(http, _ => { });
        await importer.LoginAsync($"import.manager.{tag}", ApiFixture.Password, CancellationToken.None);

        var first = await importer.ImportAsync(manifest, 100_000, CancellationToken.None);
        Assert.Equal((3, 0, 0), (first.Created, first.AlreadyImported, first.Failed));
        var second = await importer.ImportAsync(manifest, 100_000, CancellationToken.None);
        Assert.Equal((0, 3, 0), (second.Created, second.AlreadyImported, second.Failed));
        Assert.Equal(first.Outcomes.Select(o => o.PatientId), second.Outcomes.Select(o => o.PatientId));

        var keys = string.Join(", ", manifest.Patients.Select(p => $"'{p.Key}'"));
        Assert.Equal("3|3|0", await fixture.Database.ScalarAsync<string>($"""
            SELECT count(*)::text || '|' || count(*) FILTER (WHERE p.legacy_import AND c.patient_source = 'WalkIn'
                       AND c.original_sales_employee_id IS NULL AND c.responsible_sales_employee_id IS NULL)::text || '|' ||
                   (SELECT count(*) FROM scheduling.appointments a WHERE a.patient_id IN (SELECT id FROM patients.patients WHERE registration_key IN ({keys})))
                   + (SELECT count(*) FROM finance.patient_charges x WHERE x.patient_id IN (SELECT id FROM patients.patients WHERE registration_key IN ({keys})))
              FROM patients.patients p JOIN patients.patient_contacts c ON c.patient_id = p.id WHERE p.registration_key IN ({keys})
            """));
    }

    [Fact]
    public void Private_outputs_are_refused_inside_a_git_repository()
    {
        // A throwaway working tree of its own (a .git folder is what marks one), so the check does not depend on how this suite was checked out.
        var tree = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "clinic-import-tree-" + Guid.NewGuid().ToString("N")));
        try
        {
            Directory.CreateDirectory(Path.Combine(tree.FullName, ".git"));
            Assert.Throws<InvalidOperationException>(() => Outputs.EnsurePrivate(Path.Combine(tree.FullName, "private", "import-output")));
        }
        finally
        {
            tree.Delete(recursive: true);
        }

        var repository = MigrationSafetyTests.RepositoryRoot();
        // The check walks up from the path (nothing is created): a folder at the drive root is outside every repository. (The temp folder may
        // not be — a home folder can itself be a git repository, and the import then refuses it, rightly.)
        Outputs.EnsurePrivate(Path.Combine(Path.GetPathRoot(Path.GetFullPath(repository))!, "clinic-import-check-" + Guid.NewGuid().ToString("N")));
    }

    // ——— a minimal synthetic .xlsx (shared strings, inline strings, a date style) shaped like the clinic's daily sheets ———

    private static List<object?[]> Day(DateTime? date, object?[][] rows)
    {
        var sheet = new List<object?[]> { new object?[] { "عيادة داوود" } };
        sheet.AddRange(Enumerable.Range(0, 6).Select(_ => Array.Empty<object?>()));
        sheet.Add(date is null ? [] : ["التاريخ", date.Value]);
        sheet.Add(["الاسم", "NUMBER", "الإجراء", "DR", "CASH", "المصروفات"]); // row 9, like the real workbook
        sheet.AddRange(rows);
        return sheet;
    }

    private static string Workbook(params (string Name, List<object?[]> Rows)[] sheets)
    {
        var path = Path.Combine(Path.GetTempPath(), $"synthetic-{Guid.NewGuid():N}.xlsx");
        var shared = new List<string>();
        int Shared(string s)
        {
            var i = shared.IndexOf(s);
            if (i < 0)
            {
                shared.Add(s);
                i = shared.Count - 1;
            }

            return i;
        }

        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            void Entry(string name, string xml)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(xml);
            }

            const string main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var workbook = new StringBuilder($"<workbook xmlns=\"{main}\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>");
            var rels = new StringBuilder("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
            for (var s = 0; s < sheets.Length; s++)
            {
                workbook.Append(CultureInfo.InvariantCulture, $"<sheet name=\"{SecurityElement.Escape(sheets[s].Name)}\" sheetId=\"{s + 1}\" r:id=\"rId{s + 1}\"/>");
                rels.Append(CultureInfo.InvariantCulture, $"<Relationship Id=\"rId{s + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{s + 1}.xml\"/>");
                var data = new StringBuilder($"<worksheet xmlns=\"{main}\"><sheetData>");
                for (var r = 0; r < sheets[s].Rows.Count; r++)
                {
                    data.Append(CultureInfo.InvariantCulture, $"<row r=\"{r + 1}\">");
                    for (var c = 0; c < sheets[s].Rows[r].Length; c++)
                    {
                        var at = $"{(char)('A' + c)}{r + 1}";
                        data.Append(sheets[s].Rows[r][c] switch
                        {
                            null => string.Empty,
                            DateTime d => $"<c r=\"{at}\" s=\"1\"><v>{d.ToOADate().ToString(CultureInfo.InvariantCulture)}</v></c>",
                            double n => $"<c r=\"{at}\"><v>{n.ToString(CultureInfo.InvariantCulture)}</v></c>",
                            string t when c == 2 => $"<c r=\"{at}\" t=\"inlineStr\"><is><t>{SecurityElement.Escape(t)}</t></is></c>",
                            string t => $"<c r=\"{at}\" t=\"s\"><v>{Shared(t)}</v></c>",
                            var other => throw new ArgumentException(other.ToString()),
                        });
                    }

                    data.Append("</row>");
                }

                Entry($"xl/worksheets/sheet{s + 1}.xml", data.Append("</sheetData></worksheet>").ToString());
            }

            Entry("xl/workbook.xml", workbook.Append("</sheets></workbook>").ToString());
            Entry("xl/_rels/workbook.xml.rels", rels.Append("</Relationships>").ToString());
            Entry("xl/styles.xml", $"<styleSheet xmlns=\"{main}\"><cellXfs count=\"2\"><xf numFmtId=\"0\"/><xf numFmtId=\"14\"/></cellXfs></styleSheet>");
            Entry("xl/sharedStrings.xml", $"<sst xmlns=\"{main}\">" + string.Concat(shared.Select(s => $"<si><t>{SecurityElement.Escape(s)}</t></si>")) + "</sst>");
        }

        return path;
    }
}

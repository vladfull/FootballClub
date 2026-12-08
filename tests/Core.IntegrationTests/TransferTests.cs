using System.Net;
using System.Net.Http.Headers;
using System.Text;
using FootballClub.Core.IntegrationTests.Infrastructure;
using FootballClub.Core.Modules.Contracts;
using Xunit;

namespace FootballClub.Core.IntegrationTests;

/// <summary>Автомат станів трансферу (модульні тести).</summary>
public class TransferStateMachineTests
{
    private static readonly RequiredDocument[] Req = TransferFlow.Seed;
    private static Transfer New() => new(TransferDirection.In, TransferKind.Permanent, "Клуб", Guid.NewGuid());

    private static string[] DocsFor(TransferStatus target) => Req.Where(r => r.Stage == target && r.Mandatory).Select(r => r.DocType).ToArray();

    /// <summary>Без обов'язкових документів перехід неможливий і повертається список відсутніх.</summary>
    [Fact]
    public void Advance_without_docs_fails_with_missing_list()
    {
        var t = New();
        var r = t.Advance(Req, []);
        Assert.True(r.IsFailure);
        Assert.Equal("transfers.missing_documents", r.Error!.Code);
        Assert.Equal(ErrorTypeUnprocessable, r.Error.Type);
        Assert.Equal(["TermSheet"], (IReadOnlyList<string>)r.Error.Extensions!["missing"]!);
        Assert.Equal(TransferStatus.Negotiation, t.Status);
    }

    private const FootballClub.BuildingBlocks.Domain.ErrorType ErrorTypeUnprocessable = FootballClub.BuildingBlocks.Domain.ErrorType.Unprocessable;

    /// <summary>Повний шлях Negotiation → … → Registered із потрібними документами; далі — термінальний.</summary>
    [Fact]
    public void Full_path_to_registered()
    {
        var t = New(); var present = new List<string>();
        foreach (var stage in TransferFlow.Order.Skip(1))
        {
            present.AddRange(DocsFor(stage));
            Assert.True(t.Advance(Req, present).IsSuccess);
            Assert.Equal(stage, t.Status);
        }
        Assert.True(t.IsTerminal);
        Assert.Equal("transfers.terminal", t.Advance(Req, present).Error!.Code);
        Assert.True(t.Cancel("x").IsFailure);
    }

    /// <summary>Скасувати можна з будь-якого нетермінального етапу; повторно — ні.</summary>
    [Theory]
    [InlineData(TransferStatus.Negotiation)]
    [InlineData(TransferStatus.TermsAgreed)]
    [InlineData(TransferStatus.Signed)]
    [InlineData(TransferStatus.SubmittedForRegistration)]
    public void Cancel_from_any_non_terminal(TransferStatus from)
    {
        var t = New(); t.Status = from;
        Assert.True(t.Cancel("передумали").IsSuccess);
        Assert.Equal(TransferStatus.Cancelled, t.Status);
        Assert.True(t.Cancel(null).IsFailure);
        Assert.True(t.Advance(Req, []).IsFailure);
    }

    /// <summary>Необов'язкові документи перехід не блокують; тип порівнюється без урахування регістру.</summary>
    [Fact]
    public void Optional_docs_do_not_block_and_case_is_ignored()
    {
        var t = New();
        Assert.True(t.Advance(Req, ["termsheet"]).IsSuccess);
    }

    /// <summary>Next повертає null для термінальних статусів.</summary>
    [Fact]
    public void Next_is_null_for_terminal()
    {
        Assert.Null(TransferFlow.Next(TransferStatus.Registered));
        Assert.Null(TransferFlow.Next(TransferStatus.Cancelled));
        Assert.Equal(TransferStatus.TermsAgreed, TransferFlow.Next(TransferStatus.Negotiation));
    }
}

/// <summary>API трансферів.</summary>
[Collection(CoreCollection.Name)]
public class TransferApiTests(CoreFactory f)
{
    private static readonly TestUser Director = TestUser.With("SportingDirector");
    private static readonly TestUser Legal = TestUser.With("Legal");
    private static readonly string[] AllRoles =
        ["Admin", "Coach", "Medical", "SportsScience", "Scout", "SportingDirector", "Legal", "HR", "TicketManager", "Marketing", "Finance", "Executive", "Player", "Fan"];

    private static TestUser U(string role) => TestUser.With(role) with { Mfa = true };

    private async Task<Guid> WindowAsync()
    {
        var r = await f.As(Director).Send(HttpMethod.Post, "/api/v1/transfer-windows", new { name = "Літо " + Guid.NewGuid().ToString("N")[..4], opensAt = "2026-06-01", closesAt = "2026-09-01", registrationDeadline = "2026-09-05" });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Body()).GetProperty("id").GetGuid();
    }

    private async Task<Guid> CandidateAsync()
    {
        var r = await f.As(Director).Send(HttpMethod.Post, "/api/v1/candidates", new { firstName = "Трансферний", lastName = "Кандидат" + Guid.NewGuid().ToString("N")[..6], birthDate = "2001-02-03", nationalities = new[] { "UA" }, positions = new[] { "ST" } });
        return (await r.Body()).GetProperty("id").GetGuid();
    }

    private async Task<Guid> TeamAsync() =>
        (await (await f.As(TestUser.With("Admin")).Send(HttpMethod.Post, "/api/v1/teams", new { name = "T-" + Guid.NewGuid().ToString("N")[..6], category = "FirstTeam" })).Body()).GetProperty("id").GetGuid();

    private async Task<Guid> NewTransferAsync(Guid? candidate = null, decimal fee = 5_000_000m)
    {
        var r = await f.As(Director).Send(HttpMethod.Post, "/api/v1/transfers", new { direction = "In", kind = "Permanent", candidateId = candidate ?? await CandidateAsync(), counterpartyClub = "Клуб-продавець", fee, windowId = await WindowAsync() });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Body()).GetProperty("id").GetGuid();
    }

    private async Task<HttpResponseMessage> UploadAsync(TestUser u, Guid id, string docType)
    {
        var c = new MultipartFormDataContent { { new StringContent(docType), "docType" } };
        var part = new ByteArrayContent(Encoding.UTF8.GetBytes("doc " + docType)); part.Headers.ContentType = MediaTypeHeaderValue.Parse("application/pdf");
        c.Add(part, "file", docType + ".pdf");
        return await f.As(u).PostAsync($"/api/v1/transfers/{id}/documents", c);
    }

    /// <summary>Матриця 2.2: читають SD/Legal/Finance/Executive, пишуть SD/Legal.</summary>
    [Fact]
    public async Task Role_matrix()
    {
        var id = await NewTransferAsync();
        string[] read = ["SportingDirector", "Legal", "Finance", "Executive"], write = ["SportingDirector", "Legal"];
        foreach (var role in AllRoles)
        {
            var u = U(role);
            Assert.Equal(read.Contains(role) ? HttpStatusCode.OK : HttpStatusCode.Forbidden, (await f.As(u).GetAsync("/api/v1/transfers")).StatusCode);
            Assert.Equal(read.Contains(role) ? HttpStatusCode.OK : HttpStatusCode.Forbidden, (await f.As(u).GetAsync($"/api/v1/transfers/{id}")).StatusCode);
            Assert.Equal(read.Contains(role) ? HttpStatusCode.OK : HttpStatusCode.Forbidden, (await f.As(u).GetAsync("/api/v1/transfer-windows")).StatusCode);
            var w = await f.As(u).Send(HttpMethod.Post, "/api/v1/transfer-windows", new { name = "W", opensAt = "2026-06-01", closesAt = "2026-09-01", registrationDeadline = "2026-09-05" });
            Assert.Equal(write.Contains(role) ? HttpStatusCode.Created : HttpStatusCode.Forbidden, w.StatusCode);
            var a = await f.As(u).Send(HttpMethod.Post, $"/api/v1/transfers/{id}/cancel-nonexistent");
            Assert.NotEqual(HttpStatusCode.OK, a.StatusCode);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(U("Finance")).Send(HttpMethod.Post, $"/api/v1/transfers/{id}/advance")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(Director.WithoutMfa()).GetAsync("/api/v1/transfers")).StatusCode);
    }

    /// <summary>Executive не бачить суму й документи, але бачить агрегат.</summary>
    [Fact]
    public async Task Executive_has_no_fee_nor_documents_but_summary()
    {
        var id = await NewTransferAsync(fee: 9_999_000m);
        var exec = await (await f.As(U("Executive")).GetAsync($"/api/v1/transfers/{id}")).Body();
        Assert.Equal(System.Text.Json.JsonValueKind.Null, exec.GetProperty("transfer").GetProperty("fee").ValueKind);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(U("Executive")).GetAsync($"/api/v1/transfers/{id}/documents")).StatusCode);
        Assert.Equal(9_999_000m, (await (await f.As(U("Finance")).GetAsync($"/api/v1/transfers/{id}")).Body()).GetProperty("transfer").GetProperty("fee").GetDecimal());
        Assert.Equal(HttpStatusCode.OK, (await f.As(U("Executive")).GetAsync("/api/v1/transfers/summary")).StatusCode);
    }

    /// <summary>Без обов'язкових документів — 422 зі списком; із документами — просування до Registered, кандидат стає активним гравцем.</summary>
    [Fact]
    public async Task Advance_is_blocked_without_documents_then_registers_candidate_as_player()
    {
        var cand = await CandidateAsync(); var id = await NewTransferAsync(cand);
        var blocked = await f.As(Legal).Send(HttpMethod.Post, $"/api/v1/transfers/{id}/advance");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, blocked.StatusCode);
        var pb = await blocked.Body();
        Assert.Equal("transfers.missing_documents", pb.GetProperty("code").GetString());
        Assert.Equal("TermSheet", pb.GetProperty("missing")[0].GetString());

        var steps = new (string Stage, string[] Docs)[]
        {
            ("TermsAgreed", ["TermSheet"]), ("Signed", ["SignedContract", "TransferAgreement", "MedicalCertificate"]),
            ("SubmittedForRegistration", ["RegistrationForm", "PassportCopy"]), ("Registered", ["FederationConfirmation"]),
        };
        foreach (var (stage, allDocs) in steps)
        {
            var docs = allDocs;
            if (docs.Length > 1)
            {
                Assert.Equal(HttpStatusCode.Created, (await UploadAsync(Legal, id, docs[0])).StatusCode);
                var part = await f.As(Legal).Send(HttpMethod.Post, $"/api/v1/transfers/{id}/advance");
                Assert.Equal(HttpStatusCode.UnprocessableEntity, part.StatusCode);
                Assert.Equal(docs.Length - 1, (await part.Body()).GetProperty("missing").GetArrayLength());
                docs = docs[1..];
            }
            foreach (var d in docs) Assert.Equal(HttpStatusCode.Created, (await UploadAsync(Legal, id, d)).StatusCode);
            if (stage == "Registered")
            {
                var noTeam = await f.As(Legal).Send(HttpMethod.Post, $"/api/v1/transfers/{id}/advance");
                Assert.Equal(HttpStatusCode.UnprocessableEntity, noTeam.StatusCode);
                Assert.Equal("transfers.team_required", (await noTeam.Body()).GetProperty("code").GetString());
                Assert.Equal("SubmittedForRegistration", (await (await f.As(Legal).GetAsync($"/api/v1/transfers/{id}")).Body()).GetProperty("transfer").GetProperty("status").GetString());
            }
            var ok = await f.As(Legal).Send(HttpMethod.Post, $"/api/v1/transfers/{id}/advance", new { teamId = await TeamAsync() });
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            Assert.Equal(stage, (await ok.Body()).GetProperty("status").GetString());
        }
        var done = await (await f.As(Legal).GetAsync($"/api/v1/transfers/{id}")).Body();
        var playerId = done.GetProperty("transfer").GetProperty("playerId").GetGuid();
        Assert.Equal("Active", (await f.QueryAsync($"select status from team.players where id = '{playerId}'"))[0]);
        Assert.Equal(playerId.ToString(), (await f.QueryAsync($"select converted_player_id from scouting.candidates where id = '{cand}'"))[0]);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await f.As(Legal).Send(HttpMethod.Post, $"/api/v1/transfers/{id}/advance")).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await f.As(Legal).Send(HttpMethod.Post, $"/api/v1/transfers/{id}/cancel", new { reason = "пізно" })).StatusCode);
    }

    /// <summary>Якщо кандидата вже перетворено на гравця (PendingRegistration), реєстрація лише активує його, без команди.</summary>
    [Fact]
    public async Task Registered_activates_already_converted_candidate()
    {
        var cand = await CandidateAsync();
        var created = await f.As(Director).Send(HttpMethod.Post, $"/api/v1/players/from-candidate/{cand}", new { firstNameEn = "Trans", lastNameEn = "Fer", teamId = await TeamAsync(), preferredFoot = "Right", heightCm = 180, weightKg = 75, shirtNumber = (int?)null, passportNo = "AA1", guardianContact = (string?)null });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var pid = (await created.Body()).GetProperty("id").GetGuid();
        Assert.Equal("PendingRegistration", (await f.QueryAsync($"select status from team.players where id = '{pid}'"))[0]);
        var id = await NewTransferAsync(cand);
        foreach (var d in new[] { "TermSheet", "SignedContract", "TransferAgreement", "MedicalCertificate", "RegistrationForm", "PassportCopy", "FederationConfirmation" }) await UploadAsync(Legal, id, d);
        for (var i = 0; i < 4; i++) Assert.Equal(HttpStatusCode.OK, (await f.As(Legal).Send(HttpMethod.Post, $"/api/v1/transfers/{id}/advance")).StatusCode);
        Assert.Equal("Active", (await f.QueryAsync($"select status from team.players where id = '{pid}'"))[0]);
    }

    /// <summary>Скасування, валідація й завантаження документів.</summary>
    [Fact]
    public async Task Cancel_validation_and_documents()
    {
        var id = await NewTransferAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await f.As(Legal).Send(HttpMethod.Post, $"/api/v1/transfers/{Guid.NewGuid()}/advance")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.As(Legal).Send(HttpMethod.Post, "/api/v1/transfers", new { direction = "Out", kind = "Permanent", counterpartyClub = "X", windowId = await WindowAsync() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.As(Legal).Send(HttpMethod.Post, "/api/v1/transfers", new { direction = "In", kind = "LoanOut", candidateId = await CandidateAsync(), counterpartyClub = "X", windowId = await WindowAsync() })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await f.As(Legal).Send(HttpMethod.Post, "/api/v1/transfers", new { direction = "In", kind = "Permanent", candidateId = Guid.NewGuid(), counterpartyClub = "X", windowId = await WindowAsync() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.As(Legal).Send(HttpMethod.Post, "/api/v1/transfer-windows", new { name = "bad", opensAt = "2026-06-01", closesAt = "2026-05-01", registrationDeadline = "2026-09-05" })).StatusCode);

        var up = await UploadAsync(Legal, id, "TermSheet");
        var docId = (await up.Body()).GetProperty("id").GetGuid();
        Assert.False(string.IsNullOrEmpty((await (await f.As(U("Finance")).GetAsync($"/api/v1/transfers/{id}/documents/{docId}/download")).Body()).GetProperty("url").GetString()));
        Assert.Single((await (await f.As(Director).GetAsync($"/api/v1/transfers/{id}/documents")).Body()).EnumerateArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await UploadAsync(U("Finance"), id, "X")).StatusCode);

        var c = await f.As(Legal).Send(HttpMethod.Post, $"/api/v1/transfers/{id}/cancel", new { reason = "відмова гравця" });
        Assert.Equal("Cancelled", (await c.Body()).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await f.As(Legal).Send(HttpMethod.Post, $"/api/v1/transfers/{id}/cancel")).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await UploadAsync(Legal, id, "Other")).StatusCode);
    }
}

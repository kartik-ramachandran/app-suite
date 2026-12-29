namespace ContractExplainer.Api.Features;

// ── What the model returns for one piece of a contract (LlmJson) ──
public sealed class ChunkReply
{
    public string Summary { get; set; } = "";
    public string ContractType { get; set; } = "";
    public List<PartyReply> Parties { get; set; } = [];
    public List<TermReply> KeyTerms { get; set; } = [];
    public List<DateReply> KeyDates { get; set; } = [];
    public List<NoticeReply> NoticePeriods { get; set; } = [];
    public List<ObligationReply> Obligations { get; set; } = [];
    public List<QuestionReply> Questions { get; set; } = [];
    public int? TermMonths { get; set; }
}

public sealed class PartyReply { public string Name { get; set; } = ""; public string Role { get; set; } = ""; }
public sealed class TermReply { public string Category { get; set; } = "other"; public string Title { get; set; } = ""; public string Explanation { get; set; } = ""; public string Quote { get; set; } = ""; }
public sealed class DateReply { public string Label { get; set; } = ""; public string Kind { get; set; } = "other"; public string? Date { get; set; } public string Quote { get; set; } = ""; }
public sealed class NoticeReply { public string Label { get; set; } = ""; public int? Amount { get; set; } public string Unit { get; set; } = "days"; public string Before { get; set; } = "end"; public string Quote { get; set; } = ""; }
public sealed class ObligationItemReply { public string Text { get; set; } = ""; public string Quote { get; set; } = ""; }
public sealed class ObligationReply { public string Party { get; set; } = ""; public List<ObligationItemReply> Items { get; set; } = []; }
public sealed class QuestionReply { public string Question { get; set; } = ""; public string Reason { get; set; } = ""; public string Quote { get; set; } = ""; }

// ── What we store and return, quotes verified ──
public sealed class Quote
{
    public string Text { get; set; } = "";
    public bool Verified { get; set; }
    public int? Start { get; set; }
    public int? End { get; set; }
}

public sealed class Term { public string Category { get; set; } = "other"; public string Title { get; set; } = ""; public string Explanation { get; set; } = ""; public Quote? Quote { get; set; } }
public sealed class KeyDate
{
    public string Label { get; set; } = "";
    public string Kind { get; set; } = "other";
    public string? Date { get; set; }
    public bool Computed { get; set; }
    public string? Rule { get; set; }
    public Quote? Quote { get; set; }
}
public sealed class ObligationItem { public string Text { get; set; } = ""; public Quote? Quote { get; set; } }
public sealed class Obligation { public string Party { get; set; } = ""; public List<ObligationItem> Items { get; set; } = []; }
public sealed class Question { public string Text { get; set; } = ""; public string Reason { get; set; } = ""; public Quote? Quote { get; set; } }

public sealed class ContractAnalysis
{
    public string Summary { get; set; } = "";
    public string ContractType { get; set; } = "";
    public List<PartyReply> Parties { get; set; } = [];
    public List<Term> KeyTerms { get; set; } = [];
    public List<KeyDate> KeyDates { get; set; } = [];
    public List<Obligation> Obligations { get; set; } = [];
    public List<Question> Questions { get; set; } = [];
    public int Chunks { get; set; } = 1;
    public bool Truncated { get; set; }
    public int UnverifiedQuotes { get; set; }
}

// ── Rows ──
public sealed class ContractRow
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string FileName { get; set; } = "";
    public string? ContractType { get; set; }
    public string Body { get; set; } = "";
    public int TextFromImages { get; set; }
    public string? AnalysisJson { get; set; }
    public string CreatedAt { get; set; } = "";
}

public sealed class ContractListRow
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string FileName { get; set; } = "";
    public string? ContractType { get; set; }
    public int TextFromImages { get; set; }
    public int Analysed { get; set; }
    public string CreatedAt { get; set; } = "";
}

public sealed class ContractFileRow { public string FileName { get; set; } = ""; public string FileData { get; set; } = ""; }

public sealed class ContractDateRow
{
    public int Id { get; set; }
    public int ContractId { get; set; }
    public string Label { get; set; } = "";
    public string Kind { get; set; } = "other";
    public string Date { get; set; } = "";
    public int Confirmed { get; set; }
    public int Computed { get; set; }
    public string? Rule { get; set; }
}

public sealed class DateInput
{
    public string? Label { get; set; }
    public string? Kind { get; set; }
    public string? Date { get; set; }
    public bool? Confirmed { get; set; }
}

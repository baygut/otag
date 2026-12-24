using static Otag.Texts;

namespace Otag;

/// <summary>
/// How an approval is asked: in plain words what would happen, the thing itself (the message as a message), and
/// buttons that name what they do. Nothing that would be sent is left out.
/// </summary>
public sealed class ApprovalPlan
{
    public enum Signs { Check, Bin, Plane, Share, Money, Merge }

    public string Question { get; } = L("Devam edeyim mi?", "Shall I go on?");
    public string Yes { get; } = L("Onayla", "Approve");
    public string No { get; } = L("Vazgeç", "Cancel");
    public string SayYes { get; } = L("Onaylıyorum", "Approve");
    public string SayNo => IsTurkish ? Turkish.Lower(No) : No.ToLowerInvariant();
    public Signs Sign { get; } = Signs.Check;
    public bool IsRisky { get; }
    public string Service { get; }
    public IReadOnlyList<(string Name, string Value)> Rows { get; }
    public string? Message { get; }

    private static readonly string[] Texts = ["text", "body", "message", "content", "command"];
    private static readonly List<string> People = ["to", "recipient", "recipients", "user", "chat", "channel", "cc", "bcc", "email"];

    public ApprovalPlan(Approval approval)
    {
        var action = approval.Action.ToLowerInvariant();
        var words = Turkish.Split(action);
        bool Does(params string[] any) => any.Any(w => words.Contains(w) || action.StartsWith(w, StringComparison.Ordinal));
        if (Does("delete", "trash", "remove"))
        {
            (Question, Yes, No, SayYes) = (L("Silinsin mi?", "Delete this?"), L("Sil", "Delete"), L("Silme", "Don't delete"), L("Evet sil", "Yes, delete"));
            (Sign, IsRisky) = (Signs.Bin, true);
        }
        else if (Does("send", "reply", "forward", "post"))
        {
            (Question, Yes, No, SayYes) = (L("Mesaj gönderilsin mi?", "Send this message?"), L("Gönder", "Send"), L("Gönderme", "Don't send"), L("Evet gönder", "Yes, send"));
            Sign = Signs.Plane;
        }
        else if (Does("share", "invite", "publish"))
        {
            (Question, Yes, No, SayYes) = (L("Paylaşılsın mı?", "Share this?"), L("Paylaş", "Share"), L("Paylaşma", "Don't share"), L("Evet paylaş", "Yes, share"));
            Sign = Signs.Share;
        }
        else if (Does("pay", "buy", "purchase", "transfer", "refund")) (Question, Sign, IsRisky) = (L("Ödeme yapılsın mı?", "Make this payment?"), Signs.Money, true);
        else if (action == "command") Question = L("Bu komut çalışsın mı?", "Run this command?");
        else if (action == "change files") Question = L("Bu dosyalar değişsin mi?", "Change these files?");
        else if (Does("merge"))
        {
            (Question, Yes, No) = (L("Birleştirilsin mi?", "Merge this?"), L("Birleştir", "Merge"), L("Birleştirme", "Don't merge"));
            Sign = Signs.Merge;
        }
        Service = approval.Service == approval.Service.ToLowerInvariant() && approval.Service.Length > 0
            ? char.ToUpperInvariant(approval.Service[0]) + approval.Service[1..] : approval.Service;
        var shown = approval.Details.Where(d => d.Value is not ("" or "null" or "[]")).ToList();
        var message = shown.FindIndex(d => Texts.Contains(d.Name.ToLowerInvariant()));
        Message = message < 0 ? null : shown[message].Value;
        // Who first, then about what, then everything else.
        static int Rank(string key) => People.IndexOf(key) is var i and >= 0 ? i : key is "subject" or "title" ? 20 : 30;
        Rows = [.. shown.Where((_, i) => i != message).OrderBy(d => Rank(d.Name.ToLowerInvariant())).Select(d => (NameOf(d.Name), Tidy(d.Value)))];
    }

    private static string Tidy(string value) => value.Trim('[', ']', '"').Replace("\",\"", ", ");

    private static string NameOf(string key) => key.ToLowerInvariant() switch
    {
        "to" or "recipient" or "recipients" or "user" or "email" => L("Kime", "To"),
        "cc" => "Cc", "bcc" => "Bcc", "chat" => L("Sohbet", "Chat"), "channel" => L("Kanal", "Channel"), "subject" => L("Konu", "Subject"),
        "title" => L("Başlık", "Title"), "id" => L("Kimlik", "ID"), "amount" => L("Tutar", "Amount"), "file_name" or "filename" => L("Dosya", "File"),
        "name" => L("Ad", "Name"), "reason" => L("Neden", "Reason"), "files" => L("Dosyalar", "Files"), "description" => L("Açıklama", "About"),
        _ => key.Length == 0 ? "" : char.ToUpperInvariant(key[0]) + key[1..].Replace('_', ' '),
    };
}

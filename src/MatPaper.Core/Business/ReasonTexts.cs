using MatPaper.Core.Models;

namespace MatPaper.Core.Business;

/// <summary>
/// Puts what MatPaper says a value was recognised by (<see cref="FieldReason"/>) into the sentence its own pages show, word for word (its
/// <c>FieldReasons</c>). A kind of a later MatPaper is said by its source.
/// </summary>
public static class ReasonTexts
{
    /// <summary>What a person decided or confirmed needs no reason.</summary>
    public static bool IsShown(FieldReason reason) => !reason.IsConfirmed && reason.Source != "user";

    /// <summary>MatPaper proposes a name for a correspondent that does not exist yet: the only reason shown at an empty field.</summary>
    public static bool IsNameProposal(FieldReason reason) => reason is { Field: "correspondent", Source: "ai", Value: not null };

    public static string Say(FieldReason reason)
    {
        var text = SayWithoutExample(reason);
        return reason.SimilarDocument is { } title ? F("{0}, zum Beispiel {1}", "{0}, for example {1}", text, title) : text;
    }

    private static string SayWithoutExample(FieldReason reason) => reason switch
    {
        { Source: "import" } => T("Vom Import gesetzt", "Set by the import"),
        { Source: "preset" } => reason.Recipient is { } recipient ? F("Vorauswahl von {0}", "Preset of {0}", recipient) : T("Vorauswahl des Empfängers", "Preset of the recipient"),
        { Source: "ai" } or { Kind: "ai" } => reason.Value is { } value ? F("Von MatAi vorgeschlagen: {0}", "Suggested by MatAi: {0}", value) : T("Von MatAi vorgeschlagen", "Suggested by MatAi"),
        { Kind: "rule" } => T("Vom Import gesetzt", "Set by the import"),
        { Kind: "habit" } => T("Wie bei den anderen Dokumenten dieses Korrespondenten", "As with the other documents of this correspondent"),
        { Kind: "similar" } or { Source: "learned" } => Learned(reason),
        { Kind: "buyer" } => reason.Value is { } value ? F("Käufer der E-Rechnung: {0}", "Buyer of the e-invoice: {0}", value) : T("Käufer der E-Rechnung", "Buyer of the e-invoice"),
        { Kind: "seller" } => reason.Value is { } value ? F("Verkäufer der E-Rechnung: {0}", "Seller of the e-invoice: {0}", value) : T("Verkäufer der E-Rechnung", "Seller of the e-invoice"),
        { Kind: "vat" } => reason.Value is { } value ? F("USt-IdNr. {0} gefunden", "VAT ID {0} found", value) : T("USt-IdNr. gefunden", "VAT ID found"),
        { Kind: "tax" } => reason.Value is { } value ? F("Steuernummer {0} gefunden", "Tax number {0} found", value) : T("Steuernummer gefunden", "Tax number found"),
        { Kind: "iban" } => reason.Value is { } value ? F("IBAN {0} gefunden", "IBAN {0} found", value) : T("IBAN gefunden", "IBAN found"),
        { Kind: "customer" } => reason.Value is { } value ? F("Kundennummer {0} gefunden", "Customer number {0} found", value) : T("Kundennummer gefunden", "Customer number found"),
        { Kind: "mail" } => reason.Value is { } value ? F("Mailadresse {0} gefunden", "Mail address {0} found", value) : T("Mailadresse gefunden", "Mail address found"),
        { Kind: "address" } => T("Name und Anschrift im Adressfeld", "Name and address in the address field"),
        { Kind: "name" } => reason.Value is { } value ? F("Name im Text: {0}", "Name in the text: {0}", value) : T("Name im Text", "Name in the text"),
        { Kind: "sender", Field: "recipient" } => T("Ist der Absender dieses Schreibens", "Is the sender of this letter"),
        { Kind: "sender" } => T("Das Schreiben ging an diese Adresse", "This letter was written to them"),
        { Kind: "keyword" } => reason.Value is { } value ? F("Stichwort im Text: {0}", "Keyword in the text: {0}", value) : T("Stichwort im Text", "Keyword in the text"),
        { Kind: "label" } => reason.Value is { } value ? F("Im Text: {0}", "In the text: {0}", value) : T("Aus dem Text gelesen", "Read from the text"),
        { Kind: "position", Field: "title" } => T("Betreffzeile des Schreibens", "Subject line of the letter"),
        { Kind: "position" } => reason.Value is { } value ? F("Oben im Schreiben: {0}", "At the top of the letter: {0}", value) : T("Oben im Schreiben", "At the top of the letter"),
        { Kind: "file" } => T("Aus dem Dateinamen", "From the file name"),
        { Source: "einvoice" } => T("Aus der E-Rechnung", "From the e-invoice"),
        { Source: "marks" } => T("An den Angaben erkannt", "Known by its details"),
        _ => T("Aus dem Text gelesen", "Read from the text"),
    };

    /// <summary>"Wie bei 3 bestätigten Dokumenten (gleiche IBAN, Steuernummer)".</summary>
    private static string Learned(FieldReason reason)
    {
        var text = reason.Count is > 1
            ? F("Wie bei {0} bestätigten Dokumenten", "As with {0} confirmed documents", reason.Count)
            : T("Wie bei einem bestätigten Dokument", "As with a confirmed document");
        var same = reason.Identifiers.Select(IdentifierName).OfType<string>().Distinct().ToList();
        return same.Count == 0 ? text : $"{text} ({F("gleiche {0}", "same {0}", string.Join(", ", same))})";
    }

    private static string? IdentifierName(string kind) => kind switch
    {
        "iban" => "IBAN",
        "vat" => T("USt-IdNr.", "VAT ID"),
        "tax" => T("Steuernummer", "tax number"),
        "web" => T("Webadresse", "web address"),
        "ref" => T("Kundennummer", "customer number"),
        "mail" => T("Mailadresse", "mail address"),
        _ => null,
    };
}

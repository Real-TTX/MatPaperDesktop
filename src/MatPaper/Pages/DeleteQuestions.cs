using Avalonia.Controls;
using MatPaper.Core.Business;
using MatPaper.Dialogs;

namespace MatPaper.Pages;

/// <summary>
/// The questions before deleting documents, the same on the list and the document page: into the trash of the library (a folder library), deleted in MatPaper
/// (it keeps its own bin), or deleted and blocked – the same content never comes in again until it is released.
/// </summary>
internal static class DeleteQuestions
{
    public static Task<bool> AskTrashAsync(Control owner, string what, bool many) => DocumentService.HasTrash && !DocumentService.CanEmptyTrash
        ? ConfirmDialog.AskAsync(Ui.WindowOf(owner), F("{0} in den Papierkorb legen?", "Move {0} to the trash?", what),
            T("Der MatPaper-Server legt " + (many ? "sie" : "es") + " in seinen Papierkorb; unter Papierkorb " + (many ? "lassen sie sich" : "lässt es sich") +
            " jederzeit wiederherstellen.", "The MatPaper server moves " + (many ? "them" : "it") + " to its trash; you can restore " + (many ? "them" : "it") +
            " under Trash at any time."), T("In den Papierkorb", "Move to trash"), isDestructive: true)
        : DocumentService.HasTrash
        ? ConfirmDialog.AskAsync(Ui.WindowOf(owner), F("{0} in den Papierkorb legen?", "Move {0} to the trash?", what),
            T((many ? "Die Dateien kommen" : "Die Datei kommt") + " mit ihren Angaben in den Papierkorb der Bibliothek – auf allen Computern. Bis er geleert wird, " +
            (many ? "lassen sie sich" : "lässt sie sich") + " wiederherstellen.", (many ? "The files go" : "The file goes") + " to the library’s trash with " +
            (many ? "their" : "its") + " details – on every computer. Until the trash is emptied, you can restore " + (many ? "them" : "it") + "."),
            T("In den Papierkorb", "Move to trash"), isDestructive: true)
        : ConfirmDialog.AskAsync(Ui.WindowOf(owner), F("{0} löschen?", "Delete {0}?", what),
            T("Der MatPaper-Server legt " + (many ? "sie" : "es") + " in seinen Papierkorb; wiederherstellen lässt sich das dort im Browser.",
            "The MatPaper server moves " + (many ? "them" : "it") + " to its trash; you can restore " + (many ? "them" : "it") + " there in the browser."),
            T("Löschen", "Delete"), isDestructive: true);

    public static Task<bool> AskBlockAsync(Control owner, string what) => ConfirmDialog.AskAsync(Ui.WindowOf(owner), F("{0} löschen und sperren?", "Delete and block {0}?", what),
        DocumentService.HasTrash && !DocumentService.CanEmptyTrash
            ? T("Der MatPaper-Server legt es in seinen Papierkorb und sperrt den Inhalt: ein Import oder eine Suche im Speicherort nimmt dieselbe Datei nicht wieder auf, bis ein " +
              "Administrator sie auf dem MatPaper-Server freigibt.",
              "The MatPaper server moves it to its trash and blocks the content: an import or a scan of the storage location won’t take in the same file again until an " +
              "administrator releases it on the MatPaper server.")
            : (DocumentService.HasTrash ? T("Gelöscht wird in den Papierkorb. ", "It goes to the trash. ") : "") +
              T("Derselbe Inhalt wird danach nie wieder aufgenommen – weder beim Hinzufügen noch aus einem überwachten Ordner oder vom Scanner –, bis du ihn unter " +
              "Papierkorb → Gesperrte Inhalte freigibst.",
              "The same content is then never taken in again – not when adding, not from a watched folder or the scanner – until you release it under " +
              "Trash → Blocked content."), T("Löschen und sperren", "Delete and block"), isDestructive: true);
}

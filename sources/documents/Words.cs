namespace SinewPlugins.Documents;

/// <summary>The words a document writes itself, in the languages Sinew documents know; English for any other.</summary>
public sealed record Words
{
    private static readonly Words English = new();

    private static readonly Words Polish = new()
    {
        Figure = "Rysunek", Table = "Tabela", Listing = "Listing", Section = "Rozdział", Appendix = "Dodatek", Equation = "Równanie",
        Contents = "Spis treści", Figures = "Spis rysunków", Tables = "Spis tabel", Listings = "Spis listingów",
        References = "Bibliografia", Sources = "Źródła", Source = "Źródło", Abstract = "Streszczenie",
        To = "Do", From = "Od", Date = "Data", Subject = "Temat", Memo = "Notatka służbowa",
        Invoice = "Faktura", Due = "Termin płatności", Seller = "Sprzedawca", Buyer = "Nabywca", Description = "Nazwa", Quantity = "Ilość",
        Price = "Cena netto", Tax = "VAT", Amount = "Wartość netto", Net = "Razem netto", Total = "Do zapłaty", Payment = "Płatność",
        Search = "Szukaj",
        Months = ["stycznia", "lutego", "marca", "kwietnia", "maja", "czerwca", "lipca", "sierpnia", "września", "października", "listopada", "grudnia"],
    };

    private static readonly Words German = new()
    {
        Figure = "Abbildung", Table = "Tabelle", Listing = "Listing", Section = "Abschnitt", Appendix = "Anhang", Equation = "Gleichung",
        Contents = "Inhaltsverzeichnis", Figures = "Abbildungsverzeichnis", Tables = "Tabellenverzeichnis", Listings = "Listingverzeichnis",
        References = "Literatur", Sources = "Quellen", Source = "Quelle", Abstract = "Zusammenfassung",
        To = "An", From = "Von", Date = "Datum", Subject = "Betreff", Memo = "Memo",
        Invoice = "Rechnung", Due = "Zahlbar bis", Seller = "Verkäufer", Buyer = "Käufer", Description = "Beschreibung", Quantity = "Menge",
        Price = "Einzelpreis", Tax = "MwSt.", Amount = "Betrag", Net = "Nettobetrag", Total = "Gesamtbetrag", Payment = "Zahlung",
        Search = "Suchen",
        Months = ["Januar", "Februar", "März", "April", "Mai", "Juni", "Juli", "August", "September", "Oktober", "November", "Dezember"],
        DateFormat = "{0}. {1} {2}",
    };

    private static readonly Words French = new()
    {
        Figure = "Figure", Table = "Tableau", Listing = "Listing", Section = "Section", Appendix = "Annexe", Equation = "Équation",
        Contents = "Table des matières", Figures = "Table des figures", Tables = "Liste des tableaux", Listings = "Liste des listings",
        References = "Bibliographie", Sources = "Sources", Source = "Source", Abstract = "Résumé",
        To = "À", From = "De", Date = "Date", Subject = "Objet", Memo = "Note",
        Invoice = "Facture", Due = "Échéance", Seller = "Vendeur", Buyer = "Client", Description = "Désignation", Quantity = "Quantité",
        Price = "Prix unitaire", Tax = "TVA", Amount = "Montant", Net = "Total HT", Total = "Total à payer", Payment = "Paiement",
        Search = "Rechercher",
        Months = ["janvier", "février", "mars", "avril", "mai", "juin", "juillet", "août", "septembre", "octobre", "novembre", "décembre"],
    };

    private static readonly Words Spanish = new()
    {
        Figure = "Figura", Table = "Tabla", Listing = "Listado", Section = "Sección", Appendix = "Apéndice", Equation = "Ecuación",
        Contents = "Índice", Figures = "Índice de figuras", Tables = "Índice de tablas", Listings = "Índice de listados",
        References = "Bibliografía", Sources = "Fuentes", Source = "Fuente", Abstract = "Resumen",
        To = "Para", From = "De", Date = "Fecha", Subject = "Asunto", Memo = "Memorando",
        Invoice = "Factura", Due = "Vencimiento", Seller = "Vendedor", Buyer = "Cliente", Description = "Descripción", Quantity = "Cantidad",
        Price = "Precio unitario", Tax = "IVA", Amount = "Importe", Net = "Base imponible", Total = "Total a pagar", Payment = "Pago",
        Search = "Buscar",
        Months = ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"],
        DateFormat = "{0} de {1} de {2}",
    };

    public string Figure { get; init; } = "Figure";

    public string Table { get; init; } = "Table";

    public string Listing { get; init; } = "Listing";

    public string Section { get; init; } = "Section";

    public string Appendix { get; init; } = "Appendix";

    public string Equation { get; init; } = "Equation";

    public string Contents { get; init; } = "Contents";

    /// <summary>The heading of the list of figures, and below of tables and listings.</summary>
    public string Figures { get; init; } = "List of figures";

    public string Tables { get; init; } = "List of tables";

    public string Listings { get; init; } = "List of listings";

    public string References { get; init; } = "References";

    public string Sources { get; init; } = "Sources";

    /// <summary>The word before a table's source note.</summary>
    public string Source { get; init; } = "Source";

    public string Abstract { get; init; } = "Abstract";

    public string To { get; init; } = "To";

    public string From { get; init; } = "From";

    public string Date { get; init; } = "Date";

    public string Subject { get; init; } = "Subject";

    public string Memo { get; init; } = "Memorandum";

    public string Invoice { get; init; } = "Invoice";

    public string Due { get; init; } = "Due";

    public string Seller { get; init; } = "From";

    public string Buyer { get; init; } = "Bill to";

    public string Description { get; init; } = "Description";

    public string Quantity { get; init; } = "Quantity";

    public string Price { get; init; } = "Price";

    public string Tax { get; init; } = "Tax";

    public string Amount { get; init; } = "Amount";

    public string Net { get; init; } = "Net total";

    public string Total { get; init; } = "Total due";

    public string Payment { get; init; } = "Payment";

    public string Search { get; init; } = "Search";

    /// <summary>The months as they read inside a date.</summary>
    public IReadOnlyList<string> Months { get; init; } =
        ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];

    /// <summary>Day, month and year in the language's order.</summary>
    public string DateFormat { get; init; } = "{0} {1} {2}";

    public static Words For(string lang) => lang switch
    {
        "pl" => Polish,
        "de" => German,
        "fr" => French,
        "es" => Spanish,
        _ => English,
    };

    /// <summary>A date written out, such as 31 March 2026.</summary>
    public string Written(DateOnly date) => string.Format(System.Globalization.CultureInfo.InvariantCulture, DateFormat, date.Day, Months[date.Month - 1], date.Year);

    /// <summary>The heading of a list of figures, tables or listings.</summary>
    public string ListOf(string kind) => kind switch
    {
        DocListOf.Tables => Tables,
        DocListOf.Listings => Listings,
        _ => Figures,
    };
}

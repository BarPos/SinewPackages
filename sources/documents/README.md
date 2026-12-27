# documents

Typeset Sinew reports, notebooks and Markdown as PDF, Word (.docx, .doc), RTF, OpenDocument, EPUB, LaTeX,
HTML and Typst, with templates, invoices, mail merge, maths, cross-references, citations, footnotes, lists of
figures and tables, and appendices.

A [Sinew](https://github.com/BarPos/Sinew) plugin: a small program that `sinew` starts when a script uses it.
Installing it asks for confirmation, as every plugin does. It needs a Sinew with plugin contract 3.

PDF goes through [Typst](https://typst.app), which comes with the plugin (version 0.15.1, Apache-2.0; its
licence is in `typst-LICENSE.txt` next to the program). The other files are written by the plugin itself; Typst
helps with their formulas, code colours and citations. Nothing is downloaded when a document is made.

## Use

```sh
sinew add documents
```

```sinew
use documents

review = report "Quarterly review" do
  text "Revenue by month is in @fig:trend, smoothed as in [@cleveland79].^[Refunds are left out.]"
  section "Method <sec:method>" do
    show documents.math("hat(y)_i = sum_(j=1)^n w_(i j) y_j", label: "eq:loess")
    text "@eq:loess gives nearer points more weight."
  end
  section "Results" do
    show documents.figure(chart(sales, x: month, y: total) + line(), caption: "Revenue by month", label: "fig:trend")
    show documents.figure(totals, caption: "Totals by region", label: "tab:totals")
  end
end

review | save "out/review.pdf" with { author: "Analytics team", bibliography: "references.bib" }
review | save "out/review.docx" with { author: "Analytics team", bibliography: "references.bib" }
```

`sinew render notebook.md --to pdf` (or `--to docx`) renders a notebook the same way.

| Saved as | Written |
| --- | --- |
| `.pdf` | by the bundled Typst: real typesetting, hyphenation, numbered equations, a linked contents list and bookmarks; PDF/A with `pdf_standard` |
| `.docx` | Word headings and styles you can change, or your own from a reference document; footnotes, captions, contents and lists Word updates, equations Word can edit, line, bar, area and point charts Word can edit (their data too), other charts as sharp vector pictures |
| `.doc`, `.rtf` | the same document for Word 97 to 2003 and for programs that read only these; equations are pictures |
| `.odt` | the same for LibreOffice and other OpenDocument programs, with editable equations |
| `.html` | one self-contained page with numbered sections, figures, tables and equations, linked references and citations, and maths as MathML; no script unless `interactive` asks for one |
| `.epub` | an e-book (EPUB 3), one chapter per top section |
| `.tex` | LaTeX source, with its pictures and bibliography next to it, for journals that ask for it |
| `.typ` | the Typst source, with each picture next to it, to edit and typeset yourself |

With `use documents`, `save "x.html"` writes this plugin's page for any value, including charts and tables;
without it, Sinew's own HTML is used.

## Writing

Report text (and notebook Markdown) can hold:

| Write | For |
| --- | --- |
| `$x^2 + y^2$` | maths in [Typst's notation](https://typst.app/docs/reference/math/); a `$` followed by a digit is money, so `$5 and $6` stays text |
| `@fig:trend` | a reference to a labelled figure, table, listing, section, appendix or equation: "Figure 1", "Table 2", "Section 3", "Equation 1"; an `@word` that names nothing stays as written |
| `[@cleveland79]` | a citation of a bibliography entry; `[@a; @b]` for several |
| `^[text]` | a footnote |
| `section "Method <sec:method>"` | a section label; in Markdown, `## Method <sec:method>` |
| `![Caption](picture.png) <fig:p>` | in Markdown, on a line of its own: a `.png`, `.jpg` or `.svg` file as a figure; the label is optional |
| <code>```py</code> … <code>```</code> | in Markdown: code, coloured by language, Sinew included |

| Function | Adds |
| --- | --- |
| `documents.figure(value, caption?, label?)` | a chart, picture, table, styled table or code as a numbered figure, table or listing |
| `documents.math(text, label?)` | a displayed equation, numbered when it has a label |
| `documents.code(text, language?, caption?, label?)` | code, coloured by language; a numbered listing when it has a caption or label |
| `documents.toc()` | the table of contents here |
| `documents.list_of_figures()`, `list_of_tables()`, `list_of_listings()` | a list of the numbered figures, tables or listings |
| `documents.appendix()` | makes the sections after it appendices: A, B, C |
| `documents.bibliography(files?)` | the reference list here instead of at the end; `files` adds bibliography files |
| `documents.cite(key)`, `documents.ref(label)` | `[@key]` and `@label` as text, for keys and labels kept in names |
| `documents.page_break()` | a new page |
| `documents.raw(format, text)` | `"typst"`, `"html"` or `"latex"` written into that format only |
| `documents.merge(template, rows, name, by?, options?)` | writes one document for each row or group and returns a table of the files (below) |

## Mail merge

`documents.merge` writes one document per row, or per group of rows with `by`:

```sinew
seller = { from: ["Sinew Ltd", "9 High Street"], to: ["\{client\}", "\{address\}"], number: "2026/\{id\}", due: "\{due\}" }
documents.merge("invoice", lines, "out/\{client\}.pdf", by: "client", options: seller)
```

The template is `"invoice"` or another built-in layout, a `.md` or `.txt` file (or a text) with `{column}` where
values go and `{rows}` for the group's table, a Word `.docx` with the same, or a `.typ` file that reads its data
with `json(bytes(read(sys.inputs.data)))`. In a Sinew text the braces need a backslash.

## Charts in Word

In a `.docx`, line, bar, area and point charts are Word's own charts: click one to restyle it, and choose Edit Data
to change its numbers in the workbook inside the document. They keep the chart's colours, titles, legend, number
formats and logarithmic axes, in Word's own layout and the document's font. A chart Word has no match for stays a
picture: small multiples, plugin marks, rules, text labels, heat maps, points sized or coloured by a number, error
margins, highlighted rows, animations, and more than 5,000 values. `charts: "pictures"` keeps them all as pictures,
as the other formats do.

This needs a Sinew newer than 2026.12.27.22; with an older one, charts are pictures.

## Options

Options go after `save … with { … }`:

| Option | Meaning | Default |
| --- | --- | --- |
| `template` | `"article"`, `"report"` (title page, contents, top sections on new pages), `"letter"`, `"memo"`, `"invoice"`, or your own: `"house"` is `templates/house.typ` for PDF, `.docx` for Word and `.css` for HTML; a path works too | `"article"` |
| `reference` | a Word document whose styles, page setup, header and footer `.docx` files take | |
| `data` | any value your own Typst template reads as `info.data` | |
| `title`, `subtitle` | the title, and a line under it | the report's title |
| `author` | a name or a list of names | |
| `date` | a date, a text, or `true` for today; written as `31 March 2026` | |
| `abstract` | a paragraph under the title; `*emphasis*` works | |
| `paper` | `"a4"`, `"a5"`, `"a3"`, `"us-letter"` or `"us-legal"` | `"a4"` |
| `orientation` | `"portrait"` or `"landscape"` | `"portrait"` |
| `margin` | a length such as `"2.5cm"`, `"1in"`, `"20mm"` or `"36pt"`; a bare number is millimetres; at most 100 mm | `"25mm"` |
| `columns` | 1, 2 or 3 text columns | 1 |
| `font` | the body font | New Computer Modern; Cambria in Word formats |
| `fonts` | a folder, or a list of folders, with font files (`.ttf`, `.otf`) | the project's `fonts` folder |
| `size` | the body size in points, from 6 to 24 | 11 |
| `lang` | a language code; hyphenation, and the words the document writes (`"en"`, `"pl"`, `"de"`, `"fr"`, `"es"` are translated) | `"en"` |
| `toc` | a table of contents at the start; `"side"` keeps it beside the text on web pages | `true` for reports |
| `list_of_figures`, `list_of_tables`, `list_of_listings` | those lists after the contents | `false` |
| `numbering` | numbered sections | `false` for letters, memos and invoices |
| `title_page` | the title on a page of its own | `true` for reports |
| `header`, `footer` | a line of text on every page | |
| `page_numbers` | page numbers in the footer | `false` for letters, memos and invoices |
| `bibliography` | a BibTeX file (`.bib`) or a [Hayagriva](https://github.com/typst/hayagriva) file (`.yml`), or a list of them | |
| `style` | how citations look: `"ieee"`, `"apa"`, `"chicago-author-date"`, `"chicago-fullnotes"`, `"vancouver"`, `"harvard-cite-them-right"` or another of [Typst's styles](https://typst.app/docs/reference/model/bibliography/#parameters-style), or a `.csl` file | `"ieee"` |
| `to`, `from` | the addressee and sender of a letter, memo or invoice: a text, or a list of lines | |
| `subject` | a memo's or letter's subject | |
| `signature` | the name under a letter | |
| `number`, `due`, `tax`, `payment` | an invoice's number, due date, tax in percent for lines without their own, and how to pay | |
| `maths` | `"native"`, or `"pictures"` for programs that do not show equations | `"native"` |
| `charts` | in `.docx` files: `"native"` for charts Word can edit, or `"pictures"` to keep every chart exactly as Sinew draws it | `"native"` |
| `interactive` | on web pages, sort tables by a click and search long ones; adds a small script to the page | `false` |
| `pdf_standard` | keep to a PDF standard, such as `"a-2b"` or `"a-3b"` for archives or `"ua-1"` for accessibility | |
| `sources` | the list of files and queries the report read, at the end | `true` |
| `typst` | a Typst program to use instead of the bundled one | |

## Building

The plugin is a C# program built with Native AOT, one build per platform, into `bin/<platform>/`.
`bundle.sh` then adds Typst for that platform, checked against the SHA-256 in `typst.lock`. To build one
platform by hand:

```sh
../../scripts/build_plugin.sh documents linux-x64
sinew test
```

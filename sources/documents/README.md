# documents

Typeset Sinew reports and notebooks as PDF, Word (.docx), HTML and Typst, with templates, maths,
cross-references, citations, footnotes and a table of contents.

A [Sinew](https://github.com/BarPos/Sinew) plugin: a small program that `sinew` starts when a script uses it.
Installing it asks for confirmation, as every plugin does. It needs a Sinew with plugin contract 3.

PDF goes through [Typst](https://typst.app), which comes with the plugin (version 0.15.1, Apache-2.0; its
licence is in `typst-LICENSE.txt` next to the program). Word, HTML and Typst files are written by the plugin
itself. Nothing is downloaded when a document is made.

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
| `.pdf` | by the bundled Typst: real typesetting, hyphenation, numbered equations, a linked contents list and bookmarks |
| `.docx` | Word headings, styles you can change, footnotes, captions, a contents field Word fills in with page numbers when updated, maths and charts as pictures |
| `.html` | one self-contained page with numbered sections, figures, tables and equations, links for references and citations, maths as SVG, and no script of its own |
| `.typ` | the Typst source, with each picture saved next to it, to edit and typeset yourself |

With `use documents`, `save "x.html"` writes this plugin's page for any value, including charts and tables;
without it, Sinew's own HTML is used.

## Writing

Report text (and notebook Markdown) can hold:

| Write | For |
| --- | --- |
| `$x^2 + y^2$` | maths in [Typst's notation](https://typst.app/docs/reference/math/); `$5 and $6` stays text |
| `@fig:trend` | a reference to a labelled figure, table, section or equation, which reads "Figure 1"; an `@word` that names nothing stays as written |
| `[@cleveland79]` | a citation of an entry in the bibliography; several are written `[@a; @b]` |
| `^[text]` | a footnote |
| `section "Method <sec:method>"` | a section label; in Markdown, `## Method <sec:method>` |

| Function | Adds |
| --- | --- |
| `documents.figure(value, caption:, label:)` | a chart, picture, table or styled table as a numbered figure or table |
| `documents.math(text, label:)` | a displayed equation, numbered when it has a label |
| `documents.toc()` | the table of contents here |
| `documents.page_break()` | a new page |
| `documents.raw(format, text)` | Typst or HTML written into that format only |

## Options

Options go after `save … with { … }`:

| Option | Meaning | Default |
| --- | --- | --- |
| `template` | `"article"`, `"report"` (title page, contents, chapters on new pages), `"letter"` or `"memo"` | `"article"` |
| `title`, `subtitle` | the title (a report's own by default) and a line under it | |
| `author` | a name or a list of names | |
| `date` | a date, a text, or `true` for today | |
| `abstract` | a paragraph under the title | |
| `paper` | `"a4"`, `"a5"`, `"a3"`, `"us-letter"` or `"us-legal"` | `"a4"` |
| `orientation` | `"portrait"` or `"landscape"` | `"portrait"` |
| `margin` | a length such as `"2.5cm"`, `"1in"` or `"20mm"` | `"25mm"` |
| `columns` | 1, 2 or 3 text columns | 1 |
| `font`, `size` | the body font and its size in points | New Computer Modern, 11 |
| `lang` | the language of hyphenation and of words such as "Figure" (`"en"`, `"pl"`, `"de"`, `"fr"`, `"es"`) | `"en"` |
| `toc` | a table of contents at the start | true for reports |
| `numbering` | numbered sections | false for letters and memos |
| `title_page` | the title on a page of its own | true for reports |
| `header`, `footer` | a line of text on every page | |
| `page_numbers` | page numbers in the footer | false for letters and memos |
| `bibliography` | a BibTeX file | |
| `style` | citations: `"ieee"` (numbers), `"apa"`, `"chicago-author-date"` or `"harvard"` | `"ieee"` |
| `to`, `from`, `subject`, `signature` | letters and memos | |
| `sources` | the list of files the report was read from, at the end | true |
| `typst` | a Typst program to use instead of the bundled one | |

## Building

The plugin is a C# program built with Native AOT, one build per platform, into `bin/<platform>/`.
`bundle.sh` then adds Typst for that platform, checked against the SHA-256 in `typst.lock`. To build one
platform by hand:

```sh
../../scripts/build_plugin.sh documents linux-x64
sinew test
```

Not yet written: `.rtf` and `.doc`.

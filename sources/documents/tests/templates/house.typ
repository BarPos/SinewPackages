#let template(info, body) = {
  set page(fill: rgb("#fffbe8"))
  set text(font: "Libertinus Serif")
  align(center, text(2em, fill: maroon)[#info.title])
  align(center)[#info.authors.join(" & ") · #info.date · #info.data.dept]
  body
}

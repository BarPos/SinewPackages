#let d = json(bytes(read(sys.inputs.data)))
#set page("a5", flipped: true)
#align(center + horizon)[#text(3em)[Certificate] \ #d.client \ #d.rows.len() items for #d.options.dept]

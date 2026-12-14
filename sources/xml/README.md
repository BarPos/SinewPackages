# xml

Read the repeated elements of an XML file as a table with `read xml`.

A [Sinew](https://github.com/BarPos/Sinew) plugin: a small program that `sinew` starts when a script uses it.
Installing it asks for confirmation, as every plugin does.

## Use

```sh
sinew add xml
```

```sinew
use xml
orders = read xml "orders.xml"                                  # the element that repeats most
orders = read xml "orders.xml" with { rows: "order" }           # every <order>, wherever it is
orders = read xml "orders.xml" with { rows: "shop/orders/order" }
```

```xml
<order id="1" status="paid">
  <placed>2026-01-05</placed>
  <customer><name>Ada</name><city>London</city></customer>
  <total currency="EUR">12.50</total>
  <item>tea</item><item>cake</item>
</order>
```

gives the columns `id`, `status`, `placed`, `customer_name`, `customer_city`, `total_currency`, `total`
and `item` (`"tea, cake"`): attributes and child elements become columns, nested elements are named
`parent_child`, and repeated elements are joined with `, `. Column types are guessed from the text as for
CSV. Namespaces are ignored.

## Building

The plugin is a C# program built with Native AOT, one build per platform, into `bin/<platform>/`. The
plugins workflow of this repository builds all six platforms and packs the archive; to build one platform
by hand:

```sh
../../scripts/build_plugin.sh xml linux-x64
sinew test
```

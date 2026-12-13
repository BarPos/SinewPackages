# money-tools

VAT, net and gross amounts, and percentage change, for [Sinew](https://github.com/BarPos/Sinew).

```sh
sinew add money-tools
```

```sinew
use money_tools

money_tools.gross(100)            # 123: net to gross at 23%
money_tools.net(123)              # 100
money_tools.vat(246, rate: 0.23)  # 46
money_tools.change(80, 100)       # 25 (percent)

sales | money_tools.split_vat(amount)   # adds net and vat columns
```

Every function takes the VAT rate as `rate`; the default is 0.23.

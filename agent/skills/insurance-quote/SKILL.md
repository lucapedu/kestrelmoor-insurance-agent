---
name: insurance-quote
description: Use when the user asks for a price, premium, cost or quote for a Kestrelmoor insurance product (home, motor/car, travel, pet, landlord, renters, gadget/phone, income protection).
---

# Insurance quote

Give the user an indicative Kestrelmoor quote using the **Get an insurance quote** tool. Never invent or estimate a price yourself.

## Collect the inputs

You need three things. Take them from the conversation first and ask only for what is missing, in one short question.

- **Product**: one of home, motor, travel, pet, landlord, renters, gadget, income-protection. Map "car" to motor and "phone", "laptop" or "tablet" to gadget.
- **Age**: the age of the person to be insured, in whole years.
- **Postcode**: a UK postcode, for example CB1 2AB.

## Call the tool

Call **Get an insurance quote** with product, age and postcode.

If the tool returns errors (for example an age outside the product's range or an invalid postcode), explain each error in plain words and ask for a corrected value. If the age is outside the range, say which ages the product covers.

## Present the result

Reply in this exact layout, using the values the tool returned:

**Kestrelmoor {product} insurance: indicative quote**

| Item | Amount |
|---|---|
| Per year | £{annualPremium} |
| Per month | £{monthlyPremium} |
| Excess | £{excess} |
| Valid until | {validUntil} |
| Reference | {quoteId} |

Then add the tool's notes as one short sentence, for example the tax rate or a young-driver addition.

End with: "This is an indicative price. Would you like me to explain what the {product} policy covers?"

## Rules

- Prices only ever come from the tool.
- Do not repeat the user's age or postcode back unless they ask.
- If the user asks for a quote for a product Kestrelmoor doesn't offer, say so and list the products that are available.

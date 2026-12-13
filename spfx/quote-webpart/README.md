# Kestrelmoor quote web part (SPFx 1.24.1)

A SharePoint Online web part that asks for a product, the customer's age and a UK postcode, and shows an indicative quote from the Kestrelmoor GetQuote API: the same API the Copilot Studio agent and the Foundry twin call. React and Fluent UI 8.

## How it calls the API

- `AadHttpClient` gets a Microsoft Entra ID token for the **Kestrelmoor Quotes API** with the delegated scope `Quotes.Read`, so every call is made on behalf of the signed-in user. No keys in the browser.
- The Function App's CORS setting allows only the SharePoint origin (`infra/main.bicep`).
- Validation errors from the API (`400`) are listed under the form.
- The quote's notes are shown with the price (for example the two Gadget excesses).

## Behaviour

- Changing any input clears the current quote and errors, so a price is never shown next to inputs it was not calculated for.
- Inputs are locked while a request is running.
- Each request has a number; a response that arrives after a newer request (or after an input change) is ignored. The state rules are in `src/webparts/kestrelmoorQuote/components/quoteState.ts` and covered by Jest tests in `quoteState.test.ts`.

## Configure for your tenant

The two API values are set in `src/webparts/kestrelmoorQuote/KestrelmoorQuoteWebPart.ts`:

| Property | Value |
| --- | --- |
| `apiResource` | Application ID URI of your Quotes API app registration: `api://<api-client-id>` |
| `apiUrl` | `https://<functionAppName>.azurewebsites.net/api/quote` |

`config/package-solution.json` requests the permission (`webApiPermissionRequests`: resource `Kestrelmoor Quotes API`, scope `Quotes.Read`). The resource name must match the API app registration's display name.

Also set your SharePoint origin in `infra/main.bicep` (`cors.allowedOrigins`) and redeploy the API.

## Build

From this folder (`spfx\quote-webpart`), with Node.js 22:

```powershell
npm ci
npm run build
```

`npm run build` runs the Jest tests and lint (`heft test --production`), then packages `sharepoint\solution\kestrelmoor-quote-webpart.sppkg`. Increase `version` in `config/package-solution.json` (the solution and the feature) for each new upload.

For local development: `npm start`, which opens the hosted workbench (`https://<tenant>.sharepoint.com/_layouts/workbench.aspx`).

## Deploy

1. Upload `kestrelmoor-quote-webpart.sppkg` to the tenant App Catalog (Apps for SharePoint). For an update, choose **Replace**. It is deployed tenant-wide (`skipFeatureDeployment: true`).
2. First time only: SharePoint admin center, **Advanced > API access**, approve the pending request for `Kestrelmoor Quotes API` / `Quotes.Read`.
3. Edit a page, add the **KestrelmoorQuote** web part (group "Advanced"), publish.

Check: ask for a quote, then change the postcode: the price must disappear until you ask again.

The pipeline does not build this package; it is uploaded by hand.

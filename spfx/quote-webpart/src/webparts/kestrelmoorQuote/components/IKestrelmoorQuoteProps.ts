import { AadHttpClientFactory } from '@microsoft/sp-http';

export interface IKestrelmoorQuoteProps {
  aadHttpClientFactory: AadHttpClientFactory;
  /** Application ID URI of the "Kestrelmoor Quotes API" app registration, e.g. api://5ddc1fd6-... */
  apiResource: string;
  /** Full URL of the GetQuote endpoint. */
  apiUrl: string;
}

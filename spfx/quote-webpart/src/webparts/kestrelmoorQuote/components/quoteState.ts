// Pure state logic for the quote form, kept out of the component so it can be unit tested.
// Two rules fix a stale-quote bug found in review:
//  1. Any input change clears the shown quote and errors, so a price never sits next to inputs it wasn't for.
//  2. Each request gets an id; a response is applied only if it belongs to the LATEST request,
//     so a slow earlier response can't overwrite the result of a later one.

export interface IQuote {
  quoteId: string;
  product: string;
  annualPremium: number;
  monthlyPremium: number;
  excess: number;
  currency: string;
  validUntil: string;
  notes: string[];
}

export interface IQuoteState {
  loading: boolean;
  quote?: IQuote;
  errors: string[];
  latestRequestId: number;
}

export type QuoteAction =
  | { type: 'inputChanged' }
  | { type: 'requestStarted'; requestId: number }
  | { type: 'quoteReceived'; requestId: number; quote: IQuote }
  | { type: 'errorsReceived'; requestId: number; errors: string[] };

export const initialQuoteState: IQuoteState = { loading: false, quote: undefined, errors: [], latestRequestId: 0 };

export function quoteReducer(state: IQuoteState, action: QuoteAction): IQuoteState {
  switch (action.type) {
    case 'inputChanged':
      // Also invalidates any request in flight: its response no longer matches the inputs.
      return { loading: false, quote: undefined, errors: [], latestRequestId: state.latestRequestId + 1 };
    case 'requestStarted':
      return { loading: true, quote: undefined, errors: [], latestRequestId: action.requestId };
    case 'quoteReceived':
      if (action.requestId !== state.latestRequestId) return state; // stale response: ignore
      return { ...state, loading: false, quote: action.quote, errors: [] };
    case 'errorsReceived':
      if (action.requestId !== state.latestRequestId) return state;
      return { ...state, loading: false, quote: undefined, errors: action.errors };
    default:
      return state;
  }
}

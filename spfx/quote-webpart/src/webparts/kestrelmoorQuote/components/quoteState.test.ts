import { IQuote, initialQuoteState, quoteReducer } from './quoteState';

const quote = (annualPremium: number): IQuote => ({
  quoteId: 'KM-HOM-1', product: 'Home', annualPremium, monthlyPremium: annualPremium / 12,
  excess: 250, currency: 'GBP', validUntil: '2027-01-12', notes: []
});

describe('quoteReducer', () => {
  it('clears the shown quote when an input changes (Cambridge £268.80, then postcode changed)', () => {
    let s = quoteReducer(initialQuoteState, { type: 'requestStarted', requestId: 1 });
    s = quoteReducer(s, { type: 'quoteReceived', requestId: 1, quote: quote(268.8) });
    expect(s.quote?.annualPremium).toBe(268.8);

    s = quoteReducer(s, { type: 'inputChanged' });
    expect(s.quote).toBeUndefined();
    expect(s.errors).toEqual([]);
  });

  it('ignores a late response for inputs that were changed while it was in flight (London then back to Cambridge)', () => {
    let s = quoteReducer(initialQuoteState, { type: 'requestStarted', requestId: 1 }); // London
    s = quoteReducer(s, { type: 'inputChanged' });                                    // back to Cambridge
    s = quoteReducer(s, { type: 'quoteReceived', requestId: 1, quote: quote(336) });  // London price arrives late
    expect(s.quote).toBeUndefined();
    expect(s.loading).toBe(false);
  });

  it('applies only the latest of two overlapping requests', () => {
    let s = quoteReducer(initialQuoteState, { type: 'requestStarted', requestId: 1 });
    s = quoteReducer(s, { type: 'requestStarted', requestId: 2 });
    s = quoteReducer(s, { type: 'quoteReceived', requestId: 2, quote: quote(268.8) });
    s = quoteReducer(s, { type: 'quoteReceived', requestId: 1, quote: quote(336) });
    expect(s.quote?.annualPremium).toBe(268.8);
  });

  it('clears old validation errors when an input changes', () => {
    let s = quoteReducer(initialQuoteState, { type: 'requestStarted', requestId: 1 });
    s = quoteReducer(s, { type: 'errorsReceived', requestId: 1, errors: ['Postcode must be a valid UK postcode'] });
    expect(s.errors).toHaveLength(1);
    s = quoteReducer(s, { type: 'inputChanged' });
    expect(s.errors).toEqual([]);
  });
});

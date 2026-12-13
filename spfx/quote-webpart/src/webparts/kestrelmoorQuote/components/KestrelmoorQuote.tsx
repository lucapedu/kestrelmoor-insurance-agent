import * as React from 'react';
import {
  Dropdown, IDropdownOption, MessageBar, MessageBarType, PrimaryButton,
  Spinner, SpinnerSize, Stack, Text, TextField
} from '@fluentui/react';
import { AadHttpClient, HttpClientResponse } from '@microsoft/sp-http';
import type { IKestrelmoorQuoteProps } from './IKestrelmoorQuoteProps';
import { IQuote, initialQuoteState, quoteReducer } from './quoteState';

const products: IDropdownOption[] = [
  { key: 'home', text: 'Home' },
  { key: 'motor', text: 'Motor' },
  { key: 'travel', text: 'Travel' },
  { key: 'pet', text: 'Pet' },
  { key: 'landlord', text: 'Landlord' },
  { key: 'renters', text: 'Renters contents' },
  { key: 'gadget', text: 'Gadget' },
  { key: 'income-protection', text: 'Income protection' }
];

const gbp = (value: number): string =>
  value.toLocaleString('en-GB', { style: 'currency', currency: 'GBP' });

const KestrelmoorQuote: React.FC<IKestrelmoorQuoteProps> = (props) => {
  const [product, setProduct] = React.useState<string>('home');
  const [age, setAge] = React.useState<string>('40');
  const [postcode, setPostcode] = React.useState<string>('CB1 2AB');
  const [state, dispatch] = React.useReducer(quoteReducer, initialQuoteState);
  const requestCounter = React.useRef(0);
  const { loading, quote, errors } = state;

  // Any input change clears the old quote and errors (they belonged to the previous inputs).
  const inputChanged = (): void => dispatch({ type: 'inputChanged' });

  const getQuote = async (): Promise<void> => {
    const requestId = ++requestCounter.current;
    dispatch({ type: 'requestStarted', requestId });
    try {
      // Token for the Kestrelmoor Quotes API, issued for the signed-in user.
      const client: AadHttpClient = await props.aadHttpClientFactory.getClient(props.apiResource);
      const response: HttpClientResponse = await client.post(props.apiUrl, AadHttpClient.configurations.v1, {
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ product, age: Number(age), postcode })
      });

      if (response.ok) {
        dispatch({ type: 'quoteReceived', requestId, quote: await response.json() as IQuote });
      } else if (response.status === 400) {
        const body = await response.json() as { errors: string[] };
        dispatch({ type: 'errorsReceived', requestId, errors: body.errors });
      } else {
        dispatch({ type: 'errorsReceived', requestId, errors: [`The quote service returned ${response.status}. Please try again later.`] });
      }
    } catch (e) {
      dispatch({ type: 'errorsReceived', requestId, errors: [`Could not reach the quote service: ${(e as Error).message}`] });
    }
  };

  return (
    <Stack tokens={{ childrenGap: 12 }} styles={{ root: { maxWidth: 480 } }}>
      <Text variant="xLarge">Get a Kestrelmoor quote</Text>

      {/* Inputs are locked while a request is in flight, so the shown price always matches them. */}
      <Dropdown label="Product" options={products} selectedKey={product} disabled={loading}
        onChange={(_, option) => { setProduct(String(option?.key)); inputChanged(); }} />
      <TextField label="Age" type="number" value={age} disabled={loading}
        onChange={(_, value) => { setAge(value ?? ''); inputChanged(); }} />
      <TextField label="Postcode" value={postcode} disabled={loading}
        onChange={(_, value) => { setPostcode(value ?? ''); inputChanged(); }} />

      <PrimaryButton text="Get quote" onClick={() => { getQuote().catch(() => undefined); }} disabled={loading} />

      {loading && <Spinner size={SpinnerSize.medium} label="Getting your quote..." />}

      {errors.length > 0 && (
        <MessageBar messageBarType={MessageBarType.error} isMultiline>
          {errors.map((e) => <div key={e}>{e}</div>)}
        </MessageBar>
      )}

      {quote && (
        <Stack tokens={{ childrenGap: 4 }} styles={{ root: { padding: 16, border: '1px solid #c8c6c4', borderRadius: 4 } }}>
          <Text variant="large">{quote.product} insurance: indicative quote</Text>
          <Text variant="xxLarge">{gbp(quote.annualPremium)} <Text variant="medium">per year</Text></Text>
          <Text>{gbp(quote.monthlyPremium)} per month</Text>
          <Text>Excess: {gbp(quote.excess)}</Text>
          <Text>Valid until: {quote.validUntil}</Text>
          <Text variant="small">Reference {quote.quoteId}. {quote.notes.join(' ')}</Text>
        </Stack>
      )}
    </Stack>
  );
};

export default KestrelmoorQuote;

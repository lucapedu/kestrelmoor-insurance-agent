import * as React from 'react';
import {
  Dropdown, IDropdownOption, MessageBar, MessageBarType, PrimaryButton,
  Spinner, SpinnerSize, Stack, Text, TextField
} from '@fluentui/react';
import { AadHttpClient, HttpClientResponse } from '@microsoft/sp-http';
import type { IKestrelmoorQuoteProps } from './IKestrelmoorQuoteProps';

interface IQuote {
  quoteId: string;
  product: string;
  annualPremium: number;
  monthlyPremium: number;
  excess: number;
  currency: string;
  validUntil: string;
  notes: string[];
}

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
  const [loading, setLoading] = React.useState<boolean>(false);
  const [quote, setQuote] = React.useState<IQuote | undefined>(undefined);
  const [errors, setErrors] = React.useState<string[]>([]);

  const getQuote = async (): Promise<void> => {
    setLoading(true);
    setQuote(undefined);
    setErrors([]);
    try {
      // Token for the Kestrelmoor Quotes API, issued for the signed-in user.
      const client: AadHttpClient = await props.aadHttpClientFactory.getClient(props.apiResource);
      const response: HttpClientResponse = await client.post(props.apiUrl, AadHttpClient.configurations.v1, {
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ product, age: Number(age), postcode })
      });

      if (response.ok) {
        setQuote(await response.json() as IQuote);
      } else if (response.status === 400) {
        const body = await response.json() as { errors: string[] };
        setErrors(body.errors);
      } else {
        setErrors([`The quote service returned ${response.status}. Please try again later.`]);
      }
    } catch (e) {
      setErrors([`Could not reach the quote service: ${(e as Error).message}`]);
    } finally {
      setLoading(false);
    }
  };

  return (
    <Stack tokens={{ childrenGap: 12 }} styles={{ root: { maxWidth: 480 } }}>
      <Text variant="xLarge">Get a Kestrelmoor quote</Text>

      <Dropdown label="Product" options={products} selectedKey={product}
        onChange={(_, option) => setProduct(String(option?.key))} />
      <TextField label="Age" type="number" value={age}
        onChange={(_, value) => setAge(value ?? '')} />
      <TextField label="Postcode" value={postcode}
        onChange={(_, value) => setPostcode(value ?? '')} />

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

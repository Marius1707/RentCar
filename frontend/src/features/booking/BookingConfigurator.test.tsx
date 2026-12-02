import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import dayjs from 'dayjs'
import { BookingConfigurator, type BookingDraft } from './BookingConfigurator'
import { fakeFetch, renderWithApp, type FakeCall } from '../../test/render'
import type { PriceQuoteRequest, PublicExtraDto, PublicLocationDto, PublicVehicleDto } from '../../api/types'

const PARTNER = '0193a1b2-0000-7000-8000-0000000000aa'
const CENTRU = '0193a1b2-0000-7000-8000-0000000000b1'
const AEROPORT = '0193a1b2-0000-7000-8000-0000000000b2'

const vehicle: PublicVehicleDto = {
  id: '0193a1b2-0000-7000-8000-0000000000c1',
  partnerId: PARTNER,
  locationId: CENTRU,
  make: 'Skoda',
  model: 'Octavia',
  year: 2023,
  color: 'Alb',
  class: 'Compact',
  fuelType: 'Diesel',
  transmission: 'Automatic',
  seats: 5,
  features: [],
  photos: [],
  isBookable: true,
}

const location = (id: string, name: string): PublicLocationDto => ({
  id,
  partnerId: PARTNER,
  partnerName: 'AutoRent Demo SRL',
  name,
  address: 'str. 1',
  city: 'Chișinău',
  country: 'MD',
  phone: null,
  latitude: null,
  longitude: null,
  openingHours: [],
})

const extras: PublicExtraDto[] = [
  { type: 'Gps', name: 'GPS', priceType: 'PerDay', price: 50 },
  { type: 'ChildSeat', name: 'Scaun', priceType: 'PerDay', price: 40 },
]

/** The fake quote: 400 / day for 3 days, every extra 50 / day, promo "VARA10" = -10 %. */
function quote({ body }: FakeCall) {
  const request = body as PriceQuoteRequest
  const days = 3
  const extraLines = (request.extras ?? []).map((e) => ({ kind: 'Extra', description: e.type, amount: 50 * days * e.quantity, extra: e.type }))
  const rental = 400 * days
  const extrasTotal = extraLines.reduce((s, l) => s + l.amount, 0)
  const promo = request.promoCode === 'VARA10' ? -(rental + extrasTotal) * 0.1 : 0
  return {
    body: {
      partnerId: request.partnerId,
      vehicleId: request.vehicleId,
      vehicleClass: 'Compact',
      pickupAt: request.pickupAt,
      returnAt: request.returnAt,
      strategy: 'DailyTiered',
      currency: 'MDL',
      chargedDays: days,
      chargedHours: null,
      breakdown: [{ kind: 'Base', description: '3 zile × 400.00', amount: rental, extra: null }, ...extraLines, { kind: 'Deposit', description: 'Garanție', amount: 3000, extra: null }],
      rentalPrice: rental,
      extrasTotal,
      subtotal: rental + extrasTotal,
      promoDiscount: promo,
      total: rental + extrasTotal + promo,
      deposit: 3000,
      youngDriverFeeApplied: false,
    },
  }
}

function setup(onBook = vi.fn<(draft: BookingDraft) => void>()) {
  const api = fakeFetch({ 'POST /api/pricing/quote': quote })
  const from = dayjs().add(2, 'day').hour(10).minute(0).second(0).millisecond(0)
  const utils = renderWithApp(
    <BookingConfigurator
      vehicle={vehicle}
      extras={extras}
      locations={[location(CENTRU, 'Centru'), location(AEROPORT, 'Aeroport')]}
      initialFrom={from.format('YYYY-MM-DD HH:mm:ss')}
      initialTo={from.add(3, 'day').format('YYYY-MM-DD HH:mm:ss')}
      user={null}
      canBook
      bookLabel="Rezervă și plătește"
      onBook={onBook}
    />,
    { fetch: api.fetch },
  )
  const quotes = () => api.calls.filter((c) => c.path === '/api/pricing/quote').map((c) => c.body as PriceQuoteRequest)
  return { ...utils, api, onBook, from, quotes }
}

const total = () => screen.findByTestId('quote-total')

describe('BookingConfigurator', () => {
  it('shows the live offer from the quote endpoint and recalculates when an extra is added', async () => {
    const { quotes, from } = setup()

    expect(await total()).toHaveTextContent('1.200,00')
    const first = quotes()[0]
    expect(first.vehicleId).toBe(vehicle.id)
    expect(first.pickupAt).toBe(from.toDate().toISOString().replace('.000Z', 'Z')) // local picker value sent as UTC
    expect(first.extras).toEqual([])

    await userEvent.click(screen.getByRole('checkbox', { name: 'GPS' }))
    await waitFor(async () => expect(await total()).toHaveTextContent('1.350,00'))
    expect(quotes().at(-1)?.extras).toEqual([{ type: 'Gps', quantity: 1 }])
    expect(screen.getAllByText('GPS').length).toBeGreaterThanOrEqual(2) // the checkbox label and the offer line
  })

  it('applies a promo code and adds the one-way fee when returning at another branch', async () => {
    const { quotes } = setup()
    await total()

    await userEvent.type(screen.getByLabelText('Cod promoțional'), 'vara10')
    await userEvent.click(screen.getByRole('button', { name: 'Aplică' }))
    await waitFor(async () => expect(await total()).toHaveTextContent('1.080,00'))
    expect(quotes().at(-1)?.promoCode).toBe('VARA10')

    await userEvent.click(screen.getAllByLabelText('Locația de returnare')[0])
    await userEvent.click(await screen.findByRole('option', { name: /Aeroport/, hidden: true }))
    await waitFor(() => expect(quotes().at(-1)?.extras).toEqual([{ type: 'OneWayDropOff', quantity: 1 }]))
    expect(screen.getByText(/Predarea în altă locație are o taxă/)).toBeInTheDocument()
  })

  it('books with the chosen interval, extras (with quantity), return location and promo code', async () => {
    const { onBook, from } = setup()
    await total()

    await userEvent.click(screen.getByRole('checkbox', { name: 'Scaun copil / înălțător' }))
    const quantity = await screen.findByRole('textbox', { name: /Cantitate Scaun copil/ })
    await userEvent.clear(quantity)
    await userEvent.type(quantity, '2')
    await waitFor(async () => expect(await total()).toHaveTextContent('1.500,00'))

    await userEvent.click(screen.getByRole('button', { name: 'Rezervă și plătește' }))
    expect(onBook).toHaveBeenCalledTimes(1)
    expect(onBook.mock.calls[0][0]).toEqual({
      pickupAt: from.toDate().toISOString().replace('.000Z', 'Z'),
      returnAt: from.add(3, 'day').toDate().toISOString().replace('.000Z', 'Z'),
      returnLocationId: null,
      extras: [{ type: 'ChildSeat', quantity: 2 }],
      promoCode: null,
    })
  })

  it('shows the API error (with its correlation id) when the offer cannot be calculated', async () => {
    const api = fakeFetch({
      'POST /api/pricing/quote': () => ({ status: 409, body: { title: 'Pricing.NoTariff', status: 409, detail: 'Firma nu are tarif pentru această clasă.', correlationId: 'abc-123' } }),
    })
    const from = dayjs().add(2, 'day')
    renderWithApp(
      <BookingConfigurator vehicle={vehicle} extras={[]} locations={[location(CENTRU, 'Centru')]} initialFrom={from.format('YYYY-MM-DD HH:mm:ss')} initialTo={from.add(1, 'day').format('YYYY-MM-DD HH:mm:ss')} user={null} canBook bookLabel="Rezervă" onBook={vi.fn()} />,
      { fetch: api.fetch },
    )
    const alert = await screen.findByRole('alert')
    expect(within(alert).getByText('Firma nu are tarif pentru această clasă.')).toBeInTheDocument()
    expect(within(alert).getByText('Cod de referință: abc-123')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Rezervă' })).toBeDisabled()
  })
})

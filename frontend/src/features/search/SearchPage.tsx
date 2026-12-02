import { useMemo, useState } from 'react'
import { useQueries } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, useSearchParams } from 'react-router'
import {
  Badge,
  Box,
  Button,
  Card,
  Collapse,
  Container,
  Grid,
  Group,
  MultiSelect,
  NumberInput,
  Paper,
  Select,
  SimpleGrid,
  Skeleton,
  Stack,
  Text,
  Title,
} from '@mantine/core'
import { DateTimePicker } from '@mantine/dates'
import { IconAdjustments, IconCarOff, IconGasStation, IconManualGearbox, IconMapPin, IconSearch, IconUsers } from '@tabler/icons-react'
import dayjs from 'dayjs'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import { FUEL_TYPES, TRANSMISSIONS, VEHICLE_CLASSES, type AvailableVehicleDto, type FuelType, type Transmission, type VehicleClass } from '../../api/types'
import { Empty, ErrorAlert } from '../../components/feedback'
import { VehicleImage } from '../../components/VehicleImage'
import { formatMoney, localDayAt10, localToUtcIso, utcToLocal } from '../../lib/format'
import { locationsForSelection, useLocations } from './useCatalog'

type Sort = 'price' | 'priceDesc' | 'name'

function VehicleCard({ vehicle, query }: { vehicle: AvailableVehicleDto; query: string }) {
  const { t } = useTranslation()
  const name = `${vehicle.make} ${vehicle.model}`
  return (
    <Card withBorder radius="md" padding="md" component="article" aria-label={name}>
      <Card.Section>
        <VehicleImage photos={vehicle.photos} vehicleClass={vehicle.class} color={vehicle.color} alt={name} height={150} />
      </Card.Section>
      <Stack gap={6} mt="sm">
        <Group justify="space-between" wrap="nowrap" align="flex-start">
          <div>
            <Text fw={700}>{name}</Text>
            <Text size="xs" c="dimmed">
              {vehicle.year > 0 ? `${vehicle.year} · ` : ''}
              {vehicle.partnerName}
            </Text>
          </div>
          <Badge variant="light">{t(`vehicleClass.${vehicle.class}`)}</Badge>
        </Group>
        <Group gap="md">
          <Group gap={4}>
            <IconManualGearbox size={14} />
            <Text size="xs">{t(`transmission.${vehicle.transmission}`)}</Text>
          </Group>
          <Group gap={4}>
            <IconGasStation size={14} />
            <Text size="xs">{t(`fuel.${vehicle.fuelType}`)}</Text>
          </Group>
          <Group gap={4}>
            <IconUsers size={14} />
            <Text size="xs">{t('search.seats', { count: vehicle.seats })}</Text>
          </Group>
        </Group>
        <Group gap={4}>
          <IconMapPin size={14} />
          <Text size="xs" c="dimmed">
            {vehicle.locationName}, {vehicle.locationCity}
          </Text>
        </Group>
        <Group justify="space-between" align="flex-end" mt={4}>
          <div>
            <Text fw={800} size="xl" lh={1}>
              {formatMoney(vehicle.totalPrice, vehicle.currency)}
            </Text>
            <Text size="xs" c="dimmed">
              {t('search.totalFor')} · {t('search.deposit', { amount: formatMoney(vehicle.deposit, vehicle.currency) })}
            </Text>
          </div>
          <Button component={Link} to={`/vehicles/${vehicle.vehicleId}?${query}&location=${vehicle.locationId}`}>
            {t('search.choose')}
          </Button>
        </Group>
      </Stack>
    </Card>
  )
}

export function SearchPage() {
  const { t } = useTranslation()
  const api = useApi()
  const [params, setParams] = useSearchParams()
  const locations = useLocations()
  const [showFilters, setShowFilters] = useState(false)

  // The form (local until "Search"); the URL holds the submitted search, so it can be shared and reloaded
  const [where, setWhere] = useState<string | null>(params.get('where'))
  const [from, setFrom] = useState<string | null>(utcToLocal(params.get('from')) ?? localDayAt10(1))
  const [to, setTo] = useState<string | null>(utcToLocal(params.get('to')) ?? localDayAt10(4))

  const submitted = {
    where: params.get('where'),
    from: params.get('from'),
    to: params.get('to'),
    partner: params.get('partner'),
    vehicleClass: params.get('class') as VehicleClass | null,
    transmission: params.get('transmission') as Transmission | null,
    fuel: params.get('fuel') as FuelType | null,
    seats: params.get('seats') ? Number(params.get('seats')) : null,
    maxPrice: params.get('maxPrice') ? Number(params.get('maxPrice')) : null,
    features: params.getAll('feature'),
    sort: (params.get('sort') as Sort | null) ?? 'price',
  }

  const setParam = (key: string, value: string | number | null | string[]) => {
    const next = new URLSearchParams(params)
    next.delete(key)
    if (Array.isArray(value)) value.forEach((v) => next.append(key, v))
    else if (value != null && value !== '') next.set(key, String(value))
    setParams(next, { replace: true })
  }

  const intervalError = from && to && !dayjs(to).isAfter(dayjs(from)) ? t('validation.returnAfterPickup') : from && dayjs(from).isBefore(dayjs()) ? t('validation.pickupInFuture') : null

  const search = () => {
    if (!where || !from || !to || intervalError) return
    const next = new URLSearchParams(params)
    next.set('where', where)
    next.set('from', localToUtcIso(from)!)
    next.set('to', localToUtcIso(to)!)
    setParams(next)
  }

  const allLocations = locations.data ?? []
  const targets = locationsForSelection(submitted.where, allLocations, submitted.partner)
  const ready = !!(submitted.where && submitted.from && submitted.to)

  const results = useQueries({
    queries: targets.map((location) => ({
      queryKey: ['availability', location.id, submitted.from, submitted.to, submitted.vehicleClass, submitted.transmission, submitted.fuel, submitted.seats, submitted.maxPrice],
      queryFn: () =>
        unwrap(
          api.client.GET('/api/booking/availability', {
            params: {
              query: {
                LocationId: location.id,
                PickupAt: submitted.from!,
                ReturnAt: submitted.to!,
                Class: submitted.vehicleClass ?? undefined,
                Transmission: submitted.transmission ?? undefined,
                FuelType: submitted.fuel ?? undefined,
                MinSeats: submitted.seats ?? undefined,
                MaxTotalPrice: submitted.maxPrice ?? undefined,
              },
            },
          }),
        ),
      enabled: ready,
    })),
  })

  const isLoading = ready && results.some((r) => r.isPending)
  const failed = results.find((r) => r.isError)
  const vehicles = useMemo(() => results.flatMap((r) => r.data ?? []), [results])
  const featureOptions = useMemo(() => [...new Set(vehicles.flatMap((v) => v.features))].sort(), [vehicles])
  const shown = useMemo(() => {
    const filtered = vehicles.filter((v) => submitted.features.every((f) => v.features.includes(f)))
    return [...filtered].sort((a, b) =>
      submitted.sort === 'name' ? `${a.make} ${a.model}`.localeCompare(`${b.make} ${b.model}`) : submitted.sort === 'priceDesc' ? b.totalPrice - a.totalPrice : a.totalPrice - b.totalPrice,
    )
  }, [vehicles, submitted.features, submitted.sort])

  const cities = [...new Set(allLocations.map((l) => l.city))]
  const whereOptions = cities.map((city) => ({
    group: city,
    items: [
      { value: `city:${city}`, label: `${city} — ${t('search.any').toLowerCase()}` },
      ...allLocations.filter((l) => l.city === city).map((l) => ({ value: `loc:${l.id}`, label: `${l.name} · ${l.partnerName}` })),
    ],
  }))
  const partners = [...new Map(allLocations.map((l) => [l.partnerId, l.partnerName])).entries()].map(([value, label]) => ({ value, label }))
  const linkQuery = `from=${encodeURIComponent(submitted.from ?? '')}&to=${encodeURIComponent(submitted.to ?? '')}`
  const activeFilters = [submitted.partner, submitted.vehicleClass, submitted.transmission, submitted.fuel, submitted.seats, submitted.maxPrice].filter((v) => v != null).length + submitted.features.length

  return (
    <>
      <Box
        py={{ base: 32, sm: 56 }}
        style={{ background: 'linear-gradient(135deg, var(--mantine-color-blue-7), var(--mantine-color-cyan-6))' }}
      >
        <Container size="xl">
          <Stack gap="lg">
            <div>
              <Title c="white" order={1} fz={{ base: 26, sm: 38 }}>
                {t('search.heroTitle')}
              </Title>
              <Text c="white" opacity={0.9}>
                {t('search.heroText')}
              </Text>
            </div>
            <Paper p="md" radius="md" shadow="md">
              <form
                onSubmit={(e) => {
                  e.preventDefault()
                  search()
                }}
              >
                <Grid align="flex-end">
                  <Grid.Col span={{ base: 12, md: 4 }}>
                    <Select
                      label={t('search.location')}
                      placeholder={t('search.locationPlaceholder')}
                      data={whereOptions}
                      value={where}
                      onChange={setWhere}
                      searchable
                      leftSection={<IconMapPin size={16} />}
                      disabled={locations.isPending}
                      nothingFoundMessage="—"
                    />
                  </Grid.Col>
                  <Grid.Col span={{ base: 12, sm: 6, md: 3 }}>
                    <DateTimePicker label={t('search.pickupAt')} value={from} onChange={setFrom} valueFormat="DD.MM.YYYY HH:mm" minDate={dayjs().format('YYYY-MM-DD')} />
                  </Grid.Col>
                  <Grid.Col span={{ base: 12, sm: 6, md: 3 }}>
                    <DateTimePicker label={t('search.returnAt')} value={to} onChange={setTo} valueFormat="DD.MM.YYYY HH:mm" minDate={from ?? undefined} error={intervalError} />
                  </Grid.Col>
                  <Grid.Col span={{ base: 12, md: 2 }}>
                    <Button type="submit" fullWidth leftSection={<IconSearch size={16} />} disabled={!where || !from || !to || !!intervalError}>
                      {t('search.search')}
                    </Button>
                  </Grid.Col>
                </Grid>
              </form>
              {locations.isError && (
                <Box mt="sm">
                  <ErrorAlert error={locations.error} onRetry={() => locations.refetch()} />
                </Box>
              )}
            </Paper>
          </Stack>
        </Container>
      </Box>

      <Container size="xl" py="lg">
        {!ready ? (
          <Empty icon={<IconSearch />} title={t('search.startTitle')} description={t('search.startText')} />
        ) : (
          <Stack>
            <Group justify="space-between">
              <Text fw={600} aria-live="polite">
                {isLoading ? t('app.loading') : t('search.results', { count: shown.length })}
              </Text>
              <Group gap="xs">
                <Select
                  size="xs"
                  w={180}
                  aria-label={t('search.sort')}
                  value={submitted.sort}
                  onChange={(v) => setParam('sort', v)}
                  data={[
                    { value: 'price', label: t('search.sortPrice') },
                    { value: 'priceDesc', label: t('search.sortPriceDesc') },
                    { value: 'name', label: t('search.sortName') },
                  ]}
                  allowDeselect={false}
                />
                <Button size="xs" variant={showFilters ? 'light' : 'default'} leftSection={<IconAdjustments size={14} />} onClick={() => setShowFilters((s) => !s)}>
                  {t('search.filters')}
                  {activeFilters > 0 ? ` (${activeFilters})` : ''}
                </Button>
              </Group>
            </Group>

            <Collapse expanded={showFilters}>
              <Paper withBorder p="md" radius="md">
                <SimpleGrid cols={{ base: 1, xs: 2, md: 4 }}>
                  <Select label={t('search.class')} placeholder={t('search.any')} clearable data={VEHICLE_CLASSES.map((c) => ({ value: c, label: t(`vehicleClass.${c}`) }))} value={submitted.vehicleClass} onChange={(v) => setParam('class', v)} />
                  <Select label={t('search.transmission')} placeholder={t('search.any')} clearable data={TRANSMISSIONS.map((c) => ({ value: c, label: t(`transmission.${c}`) }))} value={submitted.transmission} onChange={(v) => setParam('transmission', v)} />
                  <Select label={t('search.fuel')} placeholder={t('search.any')} clearable data={FUEL_TYPES.map((c) => ({ value: c, label: t(`fuel.${c}`) }))} value={submitted.fuel} onChange={(v) => setParam('fuel', v)} />
                  <Select label={t('search.company')} placeholder={t('search.any')} clearable data={partners} value={submitted.partner} onChange={(v) => setParam('partner', v)} />
                  <NumberInput label={t('search.minSeats')} min={2} max={9} value={submitted.seats ?? ''} onChange={(v) => setParam('seats', v === '' ? null : Number(v))} />
                  <NumberInput label={t('search.maxPrice')} min={1} step={100} suffix=" MDL" value={submitted.maxPrice ?? ''} onChange={(v) => setParam('maxPrice', v === '' ? null : Number(v))} />
                  <MultiSelect label={t('search.features')} placeholder={t('search.any')} data={featureOptions} value={submitted.features} onChange={(v) => setParam('feature', v)} clearable />
                  <Stack justify="flex-end">
                    <Button
                      variant="subtle"
                      onClick={() => {
                        const next = new URLSearchParams()
                        for (const key of ['where', 'from', 'to', 'sort']) {
                          const value = params.get(key)
                          if (value) next.set(key, value)
                        }
                        setParams(next, { replace: true })
                      }}
                    >
                      {t('search.resetFilters')}
                    </Button>
                  </Stack>
                </SimpleGrid>
              </Paper>
            </Collapse>

            {failed?.isError && <ErrorAlert error={failed.error} onRetry={() => failed.refetch()} />}

            {isLoading ? (
              <SimpleGrid cols={{ base: 1, sm: 2, lg: 3 }}>
                {[0, 1, 2].map((i) => (
                  <Skeleton key={i} height={330} radius="md" />
                ))}
              </SimpleGrid>
            ) : shown.length === 0 && !failed ? (
              <Empty icon={<IconCarOff />} title={t('search.noResultsTitle')} description={t('search.noResultsText')} />
            ) : (
              <SimpleGrid cols={{ base: 1, sm: 2, lg: 3 }}>
                {shown.map((vehicle) => (
                  <VehicleCard key={vehicle.vehicleId} vehicle={vehicle} query={linkQuery} />
                ))}
              </SimpleGrid>
            )}
          </Stack>
        )}
      </Container>
    </>
  )
}

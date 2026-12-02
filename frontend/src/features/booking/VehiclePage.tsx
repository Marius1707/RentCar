import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useLocation, useNavigate, useParams, useSearchParams } from 'react-router'
import { Alert, Anchor, Badge, Breadcrumbs, Card, Container, Grid, Group, Stack, Text, Title } from '@mantine/core'
import { IconGasStation, IconManualGearbox, IconMapPin, IconUsers } from '@tabler/icons-react'
import { useMutation } from '@tanstack/react-query'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import { useAuth } from '../../auth/AuthProvider'
import { ErrorAlert, PageLoader } from '../../components/feedback'
import { VehicleImage } from '../../components/VehicleImage'
import { utcToLocal } from '../../lib/format'
import { locationLabel, useExtras, useLocations, useVehicle } from '../search/useCatalog'
import { BookingConfigurator, type BookingDraft } from './BookingConfigurator'

export function VehiclePage() {
  const { t } = useTranslation()
  const { id } = useParams()
  const [params] = useSearchParams()
  const navigate = useNavigate()
  const location = useLocation()
  const api = useApi()
  const { user } = useAuth()
  const vehicle = useVehicle(id)
  const locations = useLocations()
  const extras = useExtras(vehicle.data?.partnerId)
  const [error, setError] = useState<unknown>(null)

  const create = useMutation({
    mutationFn: (draft: BookingDraft) =>
      unwrap(
        api.client.POST('/api/booking/bookings', {
          body: { vehicleId: id!, pickupAt: draft.pickupAt, returnAt: draft.returnAt, returnLocationId: draft.returnLocationId, extras: draft.extras, promoCode: draft.promoCode },
        }),
      ),
    onSuccess: (booking) => navigate(`/bookings/${booking.id}/pay`),
    onError: setError,
  })

  if (vehicle.isPending || locations.isPending) return <PageLoader />
  if (vehicle.isError) return <Container py="xl"><ErrorAlert error={vehicle.error} onRetry={() => vehicle.refetch()} /></Container>

  const v = vehicle.data
  const name = `${v.make} ${v.model}`
  const pickupLocation = locations.data?.find((l) => l.id === v.locationId)
  const isClient = user?.role === 'Client'

  const bookLabel = !user ? t('vehicle.loginToBook') : isClient ? t('vehicle.bookNow') : t('vehicle.staffCannotBook')
  const onBook = (draft: BookingDraft) => {
    if (!user) {
      navigate('/login', { state: { from: location.pathname + location.search } })
      return
    }
    setError(null)
    create.mutate(draft)
  }

  return (
    <Container size="xl" py="lg">
      <Stack>
        <Breadcrumbs>
          <Anchor component={Link} to="/">
            {t('nav.search')}
          </Anchor>
          <Text size="sm">{name}</Text>
        </Breadcrumbs>
        <Grid gap="xl">
          <Grid.Col span={{ base: 12, md: 6 }}>
            <Card withBorder radius="md" padding="lg">
              <Card.Section>
                <VehicleImage photos={v.photos} vehicleClass={v.class} color={v.color} alt={name} height={260} />
              </Card.Section>
              <Stack mt="md" gap="sm">
                <Group justify="space-between">
                  <div>
                    <Title order={2}>{name}</Title>
                    <Text c="dimmed">{pickupLocation?.partnerName}</Text>
                  </div>
                  <Badge size="lg" variant="light">
                    {t(`vehicleClass.${v.class}`)}
                  </Badge>
                </Group>
                <Group gap="lg">
                  <Group gap={4}>
                    <IconManualGearbox size={16} />
                    <Text size="sm">{t(`transmission.${v.transmission}`)}</Text>
                  </Group>
                  <Group gap={4}>
                    <IconGasStation size={16} />
                    <Text size="sm">{t(`fuel.${v.fuelType}`)}</Text>
                  </Group>
                  <Group gap={4}>
                    <IconUsers size={16} />
                    <Text size="sm">{t('search.seats', { count: v.seats })}</Text>
                  </Group>
                </Group>
                <Text size="sm">
                  {t('vehicle.year')}: {v.year} · {t('vehicle.color')}: {v.color}
                </Text>
                <Group gap={4}>
                  <IconMapPin size={16} />
                  <Text size="sm">
                    {locationLabel(pickupLocation)} — {pickupLocation?.address}
                  </Text>
                </Group>
                <div>
                  <Text size="sm" fw={600}>
                    {t('vehicle.features')}
                  </Text>
                  {v.features.length === 0 ? (
                    <Text size="sm" c="dimmed">
                      {t('vehicle.noFeatures')}
                    </Text>
                  ) : (
                    <Group gap={6} mt={4}>
                      {v.features.map((f) => (
                        <Badge key={f} variant="outline" color="gray">
                          {f}
                        </Badge>
                      ))}
                    </Group>
                  )}
                </div>
              </Stack>
            </Card>
          </Grid.Col>
          <Grid.Col span={{ base: 12, md: 6 }}>
            <Card withBorder radius="md" padding="lg">
              <Stack>
                <Title order={3}>{t('vehicle.title')}</Title>
                {extras.isError && <ErrorAlert error={extras.error} onRetry={() => extras.refetch()} />}
                <BookingConfigurator
                  vehicle={v}
                  extras={extras.data ?? []}
                  locations={locations.data ?? []}
                  initialFrom={utcToLocal(params.get('from'))}
                  initialTo={utcToLocal(params.get('to'))}
                  user={user}
                  canBook={!user || isClient}
                  bookLabel={bookLabel}
                  booking={create.isPending}
                  onBook={onBook}
                />
                {error != null && <ErrorAlert error={error} />}
                {user && !isClient && <Alert color="gray">{t('vehicle.staffCannotBook')}</Alert>}
              </Stack>
            </Card>
          </Grid.Col>
        </Grid>
      </Stack>
    </Container>
  )
}

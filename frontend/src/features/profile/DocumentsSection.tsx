import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Button, Card, FileButton, Group, SimpleGrid, Stack, Text, ThemeIcon, Title } from '@mantine/core'
import { IconId, IconLicense, IconUpload } from '@tabler/icons-react'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import type { DocumentPhotoKind, UserDto } from '../../api/types'
import { useAuth } from '../../auth/AuthProvider'
import { ErrorAlert, notifySuccess, useNotifyError } from '../../components/feedback'
import { formatDateTime } from '../../lib/format'
import { VerificationStatus } from './PersonalSection'

const MAX_BYTES = 4 * 1024 * 1024

function readAsDataUrl(file: File): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader()
    reader.onload = () => resolve(String(reader.result))
    reader.onerror = () => reject(reader.error)
    reader.readAsDataURL(file)
  })
}

export function DocumentsSection({ user }: { user: UserDto }) {
  const { t } = useTranslation()
  const api = useApi()
  const queryClient = useQueryClient()
  const { reloadUser } = useAuth()
  const notifyError = useNotifyError()

  const photos = useQuery({ queryKey: ['me', 'document-photos'], queryFn: () => unwrap(api.client.GET('/api/identity/me/documents/photos')) })

  const upload = useMutation({
    mutationFn: async ({ kind, file }: { kind: DocumentPhotoKind; file: File }) => {
      if (!['image/jpeg', 'image/png'].includes(file.type)) throw new Error(t('profile.fileType'))
      if (file.size > MAX_BYTES) throw new Error(t('profile.fileTooLarge'))
      return unwrap(api.client.POST('/api/identity/me/documents/photos', { body: { kind, imageBase64: await readAsDataUrl(file) } }))
    },
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['me', 'document-photos'] })
      void reloadUser() // a new photo can send the verification back to "Pending"
      notifySuccess(t('profile.uploaded'))
    },
    onError: notifyError,
  })

  const kinds: { kind: DocumentPhotoKind; label: string; icon: typeof IconId }[] = [
    { kind: 'IdentityCard', label: t('profile.identityCard'), icon: IconId },
    { kind: 'DrivingLicense', label: t('profile.drivingLicense'), icon: IconLicense },
  ]

  return (
    <Stack>
      <VerificationStatus user={user} />
      <Card withBorder radius="md">
        <Title order={4}>{t('profile.uploadTitle')}</Title>
        <Text size="sm" c="dimmed" mb="md">
          {t('profile.uploadText')}
        </Text>
        {photos.isError ? (
          <ErrorAlert error={photos.error} onRetry={() => photos.refetch()} />
        ) : (
          <SimpleGrid cols={{ base: 1, sm: 2 }}>
            {kinds.map(({ kind, label, icon: Icon }) => {
              const latest = (photos.data ?? []).filter((p) => p.kind === kind).sort((a, b) => b.uploadedAt.localeCompare(a.uploadedAt))[0]
              return (
                <Card key={kind} withBorder radius="md" padding="md">
                  <Group wrap="nowrap" align="flex-start">
                    <ThemeIcon size={44} variant="light" radius="md">
                      <Icon size={26} />
                    </ThemeIcon>
                    <Stack gap={4} style={{ flex: 1 }}>
                      <Text fw={600}>{label}</Text>
                      <Text size="xs" c="dimmed">
                        {latest ? t('profile.uploadedOn', { date: formatDateTime(latest.uploadedAt) }) : t('profile.noPhoto')}
                      </Text>
                      <FileButton accept="image/jpeg,image/png" onChange={(file) => file && upload.mutate({ kind, file })}>
                        {(props) => (
                          <Button {...props} size="xs" variant="light" leftSection={<IconUpload size={14} />} loading={upload.isPending && upload.variables?.kind === kind} w="fit-content">
                            {t('profile.upload')}
                          </Button>
                        )}
                      </FileButton>
                    </Stack>
                  </Group>
                </Card>
              )
            })}
          </SimpleGrid>
        )}
        <Text size="xs" c="dimmed" mt="md">
          {t('profile.retentionNote')}
        </Text>
      </Card>
    </Stack>
  )
}

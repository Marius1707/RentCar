import { useEffect, useRef, useState, type ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { Badge, Box, Button, Card, FileButton, Group, Modal, Pagination, Stack, Text, Textarea, ThemeIcon, Title, type ButtonProps } from '@mantine/core'
import { IconCamera, IconCircleCheck, IconCircleX, IconEraser } from '@tabler/icons-react'
import { ErrorAlert } from '../../components/feedback'
import { imageToDataUrl, VEHICLE_STATUS_COLORS, type VehicleStatus } from './common'

/**
 * A button that asks before acting (spec: "confirmare înainte"), optionally with a required reason.
 * The action's error is shown in the dialog; the dialog closes on success.
 */
export function ConfirmAction({
  label,
  title,
  message,
  withReason,
  reasonLabel,
  confirmLabel,
  onConfirm,
  children,
  ...button
}: ButtonProps & {
  label: ReactNode
  title?: string
  message: ReactNode
  withReason?: boolean
  reasonLabel?: string
  confirmLabel?: string
  onConfirm(reason: string): Promise<unknown>
  children?: ReactNode
}) {
  const { t } = useTranslation()
  const [opened, setOpened] = useState(false)
  const [reason, setReason] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<unknown>(null)

  const close = () => {
    setOpened(false)
    setReason('')
    setError(null)
  }

  const run = async () => {
    setBusy(true)
    setError(null)
    try {
      await onConfirm(reason.trim())
      close()
    } catch (e) {
      setError(e)
    } finally {
      setBusy(false)
    }
  }

  return (
    <>
      <Button {...button} onClick={() => setOpened(true)}>
        {label}
      </Button>
      <Modal opened={opened} onClose={close} title={title ?? t('op.common.confirmTitle')} centered>
        <Stack>
          {typeof message === 'string' ? <Text size="sm">{message}</Text> : message}
          {children}
          {withReason && (
            <Textarea label={reasonLabel ?? t('op.common.reason')} value={reason} onChange={(e) => setReason(e.currentTarget.value)} autosize minRows={2} required data-autofocus />
          )}
          {error != null && <ErrorAlert error={error} />}
          <Group justify="flex-end">
            <Button variant="default" onClick={close}>
              {t('app.cancel')}
            </Button>
            <Button color={button.color} onClick={run} loading={busy} disabled={withReason && !reason.trim()}>
              {confirmLabel ?? t('app.confirm')}
            </Button>
          </Group>
        </Stack>
      </Modal>
    </>
  )
}

/** Drawing pad for the client's signature (finger / stylus / mouse); returns a PNG data URL. */
export function SignaturePad({ onSave, saving }: { onSave(dataUrl: string): void; saving?: boolean }) {
  const { t } = useTranslation()
  const canvas = useRef<HTMLCanvasElement>(null)
  const drawing = useRef(false)
  const [empty, setEmpty] = useState(true)

  useEffect(() => {
    const c = canvas.current
    if (!c) return
    const ratio = window.devicePixelRatio || 1
    c.width = c.offsetWidth * ratio
    c.height = c.offsetHeight * ratio
    const ctx = c.getContext('2d')
    if (!ctx) return
    ctx.scale(ratio, ratio)
    ctx.lineWidth = 2.5
    ctx.lineCap = 'round'
    ctx.lineJoin = 'round'
    ctx.strokeStyle = '#1a1b1e'
  }, [])

  const point = (e: React.PointerEvent<HTMLCanvasElement>) => {
    const rect = e.currentTarget.getBoundingClientRect()
    return { x: e.clientX - rect.left, y: e.clientY - rect.top }
  }

  const clear = () => {
    const c = canvas.current
    c?.getContext('2d')?.clearRect(0, 0, c.width, c.height)
    setEmpty(true)
  }

  return (
    <Stack gap="xs">
      <Box style={{ border: '2px dashed var(--mantine-color-default-border)', borderRadius: 8, background: 'white', touchAction: 'none' }}>
        <canvas
          ref={canvas}
          data-testid="signature-pad"
          aria-label={t('op.handover.drawSignature')}
          style={{ width: '100%', height: 180, display: 'block', cursor: 'crosshair' }}
          onPointerDown={(e) => {
            drawing.current = true
            e.currentTarget.setPointerCapture?.(e.pointerId)
            const ctx = e.currentTarget.getContext('2d')
            const p = point(e)
            ctx?.beginPath()
            ctx?.moveTo(p.x, p.y)
          }}
          onPointerMove={(e) => {
            if (!drawing.current) return
            const ctx = e.currentTarget.getContext('2d')
            const p = point(e)
            ctx?.lineTo(p.x, p.y)
            ctx?.stroke()
            setEmpty(false)
          }}
          onPointerUp={() => (drawing.current = false)}
          onPointerLeave={() => (drawing.current = false)}
        />
      </Box>
      <Text size="xs" c="dimmed">
        {t('op.handover.drawHint')}
      </Text>
      <Group justify="space-between">
        <Button variant="default" leftSection={<IconEraser size={16} />} onClick={clear}>
          {t('op.handover.clear')}
        </Button>
        <Button disabled={empty} loading={saving} onClick={() => canvas.current && onSave(canvas.current.toDataURL('image/png'))}>
          {t('op.handover.saveSignature')}
        </Button>
      </Group>
    </Stack>
  )
}

/** Opens the camera on phones / tablets (capture="environment") or the file picker on desktop; returns a compressed data URL. */
export function PhotoButton({ onPhoto, loading, label }: { onPhoto(dataUrl: string): void; loading?: boolean; label?: string }) {
  const { t } = useTranslation()
  return (
    <FileButton accept="image/jpeg,image/png" capture="environment" onChange={async (file) => file && onPhoto(await imageToDataUrl(file))}>
      {(props) => (
        <Button {...props} size="xs" variant="light" leftSection={<IconCamera size={14} />} loading={loading}>
          {label ?? t('op.takeBack.takePhoto')}
        </Button>
      )}
    </FileButton>
  )
}

export function VehicleStatusBadge({ status }: { status: VehicleStatus }) {
  const { t } = useTranslation()
  return (
    <Badge color={VEHICLE_STATUS_COLORS[status]} variant="light">
      {t(`op.vehicleStatus.${status}`)}
    </Badge>
  )
}

export function StatTile({ label, value, hint, color = 'blue', icon }: { label: string; value: ReactNode; hint?: ReactNode; color?: string; icon?: ReactNode }) {
  return (
    <Card withBorder radius="md" padding="md">
      <Group justify="space-between" align="flex-start" wrap="nowrap">
        <div>
          <Text size="xs" c="dimmed" tt="uppercase" fw={600}>
            {label}
          </Text>
          <Title order={3} mt={4}>
            {value}
          </Title>
          {hint && (
            <Text size="xs" c="dimmed" mt={2}>
              {hint}
            </Text>
          )}
        </div>
        {icon && (
          <ThemeIcon variant="light" color={color} size={38} radius="md">
            {icon}
          </ThemeIcon>
        )}
      </Group>
    </Card>
  )
}

/** One requirement of a wizard step: green when met, red with what is missing otherwise. */
export function Requirement({ ok, children }: { ok: boolean; children: ReactNode }) {
  return (
    <Group gap="xs" wrap="nowrap" align="flex-start" data-testid={ok ? 'requirement-ok' : 'requirement-missing'}>
      {ok ? <IconCircleCheck size={20} color="var(--mantine-color-green-6)" /> : <IconCircleX size={20} color="var(--mantine-color-red-6)" />}
      <Text size="sm">{children}</Text>
    </Group>
  )
}

export function Pager({ page, total, pageSize, onChange }: { page: number; total: number; pageSize: number; onChange(page: number): void }) {
  const pages = Math.max(1, Math.ceil(total / pageSize))
  if (pages <= 1) return null
  return (
    <Group justify="center" mt="md">
      <Pagination value={page} total={pages} onChange={onChange} size="sm" />
    </Group>
  )
}

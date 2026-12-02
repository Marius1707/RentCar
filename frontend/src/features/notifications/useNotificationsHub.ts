import { useEffect, useState } from 'react'
import { HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr'
import { useQueryClient } from '@tanstack/react-query'
import { notifications } from '@mantine/notifications'
import { useApiContext } from '../../api/ApiProvider'
import type { InAppNotificationDto } from '../../api/types'
import { useAuth } from '../../auth/AuthProvider'

export const notificationKeys = {
  all: ['notifications'] as const,
  unread: ['notifications', 'unread-count'] as const,
  list: (unreadOnly: boolean) => ['notifications', 'list', unreadOnly] as const,
}

/**
 * Real-time in-app notifications: SignalR hub /hubs/notifications (token in access_token, refreshed through the HTTP layer).
 * Each "notification" message shows a toast and refreshes the bell; reconnects automatically.
 */
export function useNotificationsHub(): boolean {
  const { user } = useAuth()
  const { api, session } = useApiContext()
  const queryClient = useQueryClient()
  const [connected, setConnected] = useState(false)
  const userId = user?.id

  useEffect(() => {
    if (!userId) return
    let disposed = false

    const connection = new HubConnectionBuilder()
      .withUrl(`${api.baseUrl}/hubs/notifications`, {
        accessTokenFactory: async () => {
          const current = session.current
          if (current && Date.parse(current.accessTokenExpiresAt) - Date.now() < 30_000) await api.refresh()
          return session.current?.accessToken ?? ''
        },
      })
      .withAutomaticReconnect()
      .configureLogging(LogLevel.Warning)
      .build()

    connection.on('notification', (notification: InAppNotificationDto) => {
      void queryClient.invalidateQueries({ queryKey: notificationKeys.all })
      notifications.show({ title: notification.title, message: notification.body, color: 'blue', autoClose: 7000 })
    })
    // Staff of a company also get "partnerEvent" (something happened in the company): the operator screens refresh
    connection.on('partnerEvent', () => {
      void queryClient.invalidateQueries({ queryKey: ['op'] })
    })
    connection.onreconnecting(() => setConnected(false))
    connection.onreconnected(() => {
      setConnected(true)
      void queryClient.invalidateQueries({ queryKey: notificationKeys.all })
    })
    connection.onclose(() => setConnected(false))

    connection
      .start()
      .then(() => {
        if (disposed) void connection.stop()
        else setConnected(true)
      })
      .catch(() => setConnected(false))

    return () => {
      disposed = true
      if (connection.state !== HubConnectionState.Disconnected) void connection.stop()
      setConnected(false)
    }
  }, [userId, api, session, queryClient])

  return connected
}

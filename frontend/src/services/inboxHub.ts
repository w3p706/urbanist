import { HubConnectionBuilder, HubConnectionState, LogLevel, type HubConnection } from '@microsoft/signalr'
import type { InboxItemDto, InboxItemsReadEventDto } from '@/types/models'

export interface InboxHubHandlers {
  onCreated: (item: InboxItemDto) => void
  onRead: (evt: InboxItemsReadEventDto) => void
  /** Access or comments changed on the server: counters and lists must be reloaded. */
  onInvalidated: () => void
  /** Connection (re-)established: events may have been missed while offline. */
  onResync: () => void
}

const RECONNECT_DELAYS_MS = [0, 1500, 3000, 5000, 10000, 30000]

/**
 * Session-wide SignalR connection that only listens to the personal `user:{id}` group, so that inbox updates arrive
 * on every page (workspace overview, administration, studio) regardless of an open workspace.
 */
class InboxHubClient {
  private connection: HubConnection | null = null
  private lastGetToken: (() => string | Promise<string>) | null = null
  private lastHandlers: InboxHubHandlers | null = null

  async start(getToken: () => string | Promise<string>, handlers: InboxHubHandlers): Promise<void> {
    await this.stop()

    this.lastGetToken = getToken
    this.lastHandlers = handlers

    const connection = new HubConnectionBuilder()
      .withUrl('/hubs/collaboration', { accessTokenFactory: () => getToken() })
      .withAutomaticReconnect({
        nextRetryDelayInMilliseconds(retryContext) {
          if (
            !sessionStorage.getItem('ea_auth_token') &&
            !sessionStorage.getItem('ea_refresh_token')
          ) {
            return null
          }
          return RECONNECT_DELAYS_MS[retryContext.previousRetryCount] ?? null
        },
      })
      .configureLogging(LogLevel.Warning)
      .build()

    connection.on('InboxItemCreated', (item: InboxItemDto) => handlers.onCreated(item))
    connection.on('InboxItemsRead', (evt: InboxItemsReadEventDto) => handlers.onRead(evt))
    connection.on('InboxInvalidated', () => handlers.onInvalidated())
    connection.onreconnected(() => handlers.onResync())

    this.connection = connection
    try {
      await connection.start()
    } catch (err) {
      // Non-fatal: the counter still loads via REST; ensureConnected() retries on wake/online.
      console.warn('Inbox SignalR connection failed:', err)
    }
  }

  async ensureConnected(): Promise<void> {
    if (!this.lastGetToken || !this.lastHandlers) return
    if (this.connection && this.connection.state !== HubConnectionState.Disconnected) return
    await this.start(this.lastGetToken, this.lastHandlers)
    this.lastHandlers.onResync()
  }

  async stop(): Promise<void> {
    const conn = this.connection
    this.connection = null
    this.lastGetToken = null
    this.lastHandlers = null
    if (!conn) return
    try {
      if (conn.state !== HubConnectionState.Disconnected) await conn.stop()
    } catch {
      // Ignore teardown errors
    }
  }
}

export const inboxHub = new InboxHubClient()

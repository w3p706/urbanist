import { defineStore } from 'pinia'
import { ref } from 'vue'

export type ToastType = 'info' | 'success' | 'warning' | 'error'

export interface ToastItem {
  id: number
  type: ToastType
  message: string
}

let nextToastId = 1

export const useToastStore = defineStore('toast', () => {
  const toasts = ref<ToastItem[]>([])

  function push(message: string, type: ToastType = 'info', durationMs = 3600) {
    const id = nextToastId++
    toasts.value.push({ id, type, message })
    if (durationMs > 0) {
      setTimeout(() => remove(id), durationMs)
    }
  }

  function remove(id: number) {
    toasts.value = toasts.value.filter((t) => t.id !== id)
  }

  return {
    toasts,
    push,
    remove,
    success: (msg: string) => push(msg, 'success', 3000),
    error: (msg: string) => push(msg, 'error', 5000),
    info: (msg: string) => push(msg, 'info', 3000),
    warning: (msg: string) => push(msg, 'warning', 4000),
  }
})

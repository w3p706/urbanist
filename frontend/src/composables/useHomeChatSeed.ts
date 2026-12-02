import { ref } from 'vue'
import type { AiChatFocusDto } from '@/types/models'

/** Context handed from a card/row (AI icon) to the home page chat tab. */
export interface HomeChatSeed {
  label: string
  prompt: string
  focus: AiChatFocusDto
}

// Module-level state: the AI icon and the chat tab live in different components of the same page.
const pending = ref<HomeChatSeed | null>(null)
const requestCounter = ref(0)

export function useHomeChatSeed() {
  return {
    pending,
    requestCounter,
    /** Called by the AI icons; the page switches to the chat tab and the chat consumes the seed. */
    request(seed: HomeChatSeed) {
      pending.value = seed
      requestCounter.value += 1
    },
    /** Returns the pending seed once. */
    consume(): HomeChatSeed | null {
      const seed = pending.value
      pending.value = null
      return seed
    },
  }
}

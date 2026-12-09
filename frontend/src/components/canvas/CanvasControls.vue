<script setup lang="ts">
import { computed } from 'vue'
import { Panel, useVueFlow } from '@vue-flow/core'
import { ControlButton } from '@vue-flow/controls'
import { Fullscreen, Lock, LockOpen, Maximize, Minimize, Minus, Plus } from 'lucide-vue-next'

/**
 * Zoom controls of the canvas. Replaces the stock Vue Flow `Controls`, whose buttons cannot carry a tooltip or an
 * accessible name. Look and behaviour (zoom, fit view, lock) stay the same; the focus mode switch is added.
 */
defineProps<{ fullscreen?: boolean }>()
const emit = defineEmits<{ 'toggle-fullscreen': [] }>()

const { zoomIn, zoomOut, fitView, setInteractive, nodesDraggable, nodesConnectable, elementsSelectable, viewport, minZoom, maxZoom } =
  useVueFlow()

const isInteractive = computed(() => nodesDraggable.value || nodesConnectable.value || elementsSelectable.value)
const minZoomReached = computed(() => viewport.value.zoom <= minZoom.value)
const maxZoomReached = computed(() => viewport.value.zoom >= maxZoom.value)
</script>

<template>
  <Panel class="vue-flow__controls" position="bottom-left">
    <ControlButton
      class="vue-flow__controls-zoomin"
      title="Vergrössern"
      aria-label="Vergrössern"
      :disabled="maxZoomReached"
      @click="zoomIn()"
    >
      <Plus :size="14" />
    </ControlButton>
    <ControlButton
      class="vue-flow__controls-zoomout"
      title="Verkleinern"
      aria-label="Verkleinern"
      :disabled="minZoomReached"
      @click="zoomOut()"
    >
      <Minus :size="14" />
    </ControlButton>
    <ControlButton
      class="vue-flow__controls-fitview"
      title="Ansicht einpassen"
      aria-label="Ansicht einpassen"
      @click="fitView({ padding: 0.2, duration: 250 })"
    >
      <Fullscreen :size="14" />
    </ControlButton>
    <ControlButton
      class="vue-flow__controls-interactive"
      :title="isInteractive ? 'Zeichenfläche sperren' : 'Zeichenfläche entsperren'"
      :aria-label="isInteractive ? 'Zeichenfläche sperren' : 'Zeichenfläche entsperren'"
      :aria-pressed="!isInteractive"
      @click="setInteractive(!isInteractive)"
    >
      <LockOpen v-if="isInteractive" :size="14" />
      <Lock v-else :size="14" />
    </ControlButton>
    <ControlButton
      :title="fullscreen ? 'Vollbild beenden (Esc)' : 'Vollbild (F)'"
      :aria-label="fullscreen ? 'Vollbild beenden' : 'Vollbild'"
      :aria-pressed="Boolean(fullscreen)"
      @click="emit('toggle-fullscreen')"
    >
      <Minimize v-if="fullscreen" :size="14" />
      <Maximize v-else :size="14" />
    </ControlButton>
  </Panel>
</template>

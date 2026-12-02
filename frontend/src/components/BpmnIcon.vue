<script setup lang="ts">
import type { BpmnEventDefinition, BpmnLoopCharacteristic, ElementType } from '@/types/models'

withDefaults(
  defineProps<{
    type?: ElementType
    eventDefinition?: BpmnEventDefinition | null
    filled?: boolean
    loopCharacteristic?: BpmnLoopCharacteristic | null
    marker?: 'ad-hoc' | 'compensation' | 'collapsed' | null
    size?: number
  }>(),
  {
    type: undefined,
    eventDefinition: null,
    filled: false,
    loopCharacteristic: null,
    marker: null,
    size: 16,
  },
)
</script>

<template>
  <!-- Mode 1: Event Trigger Definition Icon (Catch = hollow, Throw/End = filled) -->
  <svg
    v-if="eventDefinition && eventDefinition !== 'None'"
    :width="size"
    :height="size"
    viewBox="0 0 20 20"
    fill="none"
    stroke="currentColor"
    stroke-width="1.5"
    stroke-linecap="round"
    stroke-linejoin="round"
    class="bpmn-icon"
    aria-hidden="true"
  >
    <!-- Message (Envelope) -->
    <template v-if="eventDefinition === 'Message'">
      <rect x="3" y="5.2" width="14" height="9.6" rx="1" :fill="filled ? 'currentColor' : 'none'" />
      <polyline
        points="3.5,5.8 10,10.8 16.5,5.8"
        :stroke="filled ? '#ffffff' : 'currentColor'"
        stroke-width="1.4"
      />
    </template>

    <!-- Timer (Clock) -->
    <template v-else-if="eventDefinition === 'Timer'">
      <circle cx="10" cy="10" r="6.8" />
      <line x1="10" y1="5.2" x2="10" y2="10" />
      <line x1="10" y1="10" x2="13.5" y2="11.5" />
      <line x1="10" y1="3.4" x2="10" y2="4.6" />
      <line x1="16.6" y1="10" x2="15.4" y2="10" />
      <line x1="10" y1="16.6" x2="10" y2="15.4" />
      <line x1="3.4" y1="10" x2="4.6" y2="10" />
    </template>

    <!-- Error (Lightning Bolt) -->
    <template v-else-if="eventDefinition === 'Error'">
      <polygon
        points="4.2,14.8 7.8,6.2 11.4,10.2 15.8,5.2 12.2,13.8 8.6,9.8"
        :fill="filled ? 'currentColor' : 'none'"
      />
    </template>

    <!-- Escalation (Upward Arrowhead) -->
    <template v-else-if="eventDefinition === 'Escalation'">
      <polygon points="10,3.5 15.6,15.5 10,12 4.4,15.5" :fill="filled ? 'currentColor' : 'none'" />
    </template>

    <!-- Cancel (Bold X) -->
    <template v-else-if="eventDefinition === 'Cancel'">
      <polygon
        points="5.2,3.8 10,8.6 14.8,3.8 16.2,5.2 11.4,10 16.2,14.8 14.8,16.2 10,11.4 5.2,16.2 3.8,14.8 8.6,10 3.8,5.2"
        :fill="filled ? 'currentColor' : 'none'"
        stroke-width="1.2"
      />
    </template>

    <!-- Compensation (Double Rewind Triangles) -->
    <template v-else-if="eventDefinition === 'Compensation'">
      <polygon points="10,5.5 10,14.5 3.6,10" :fill="filled ? 'currentColor' : 'none'" />
      <polygon points="16.4,5.5 16.4,14.5 10,10" :fill="filled ? 'currentColor' : 'none'" />
    </template>

    <!-- Conditional (Document with Lines) -->
    <template v-else-if="eventDefinition === 'Conditional'">
      <rect x="4.8" y="3.5" width="10.4" height="13" rx="0.8" />
      <line x1="7" y1="7" x2="13" y2="7" />
      <line x1="7" y1="10" x2="13" y2="10" />
      <line x1="7" y1="13" x2="11.5" y2="13" />
    </template>

    <!-- Link (Right Block Arrow) -->
    <template v-else-if="eventDefinition === 'Link'">
      <polygon
        points="3.8,7.6 11.2,7.6 11.2,4.8 16.6,10 11.2,15.2 11.2,12.4 3.8,12.4"
        :fill="filled ? 'currentColor' : 'none'"
      />
    </template>

    <!-- Signal (Equilateral Triangle) -->
    <template v-else-if="eventDefinition === 'Signal'">
      <polygon points="10,4 16,14.8 4,14.8" :fill="filled ? 'currentColor' : 'none'" />
    </template>

    <!-- Terminate (Solid Circle) -->
    <template v-else-if="eventDefinition === 'Terminate'">
      <circle cx="10" cy="10" r="6" fill="currentColor" stroke="none" />
    </template>

    <!-- Multiple (Pentagon) -->
    <template v-else-if="eventDefinition === 'Multiple'">
      <polygon
        points="10,3.5 16.2,8.1 13.8,15.4 6.2,15.4 3.8,8.1"
        :fill="filled ? 'currentColor' : 'none'"
      />
    </template>

    <!-- Parallel Multiple (Hollow Cross / Plus) -->
    <template v-else-if="eventDefinition === 'ParallelMultiple'">
      <polygon
        points="8.2,3.5 11.8,3.5 11.8,8.2 16.5,8.2 16.5,11.8 11.8,11.8 11.8,16.5 8.2,16.5 8.2,11.8 3.5,11.8 3.5,8.2 8.2,8.2"
        :fill="filled ? 'currentColor' : 'none'"
      />
    </template>
  </svg>

  <!-- Mode 2: Activity Bottom Markers -->
  <svg
    v-else-if="loopCharacteristic && loopCharacteristic !== 'None'"
    :width="size"
    :height="size"
    viewBox="0 0 20 20"
    fill="none"
    stroke="currentColor"
    stroke-width="1.8"
    stroke-linecap="round"
    stroke-linejoin="round"
    class="bpmn-icon"
    aria-hidden="true"
  >
    <template v-if="loopCharacteristic === 'StandardLoop'">
      <path d="M6.2 14.2A5.8 5.8 0 1 1 13.8 14.2" />
      <polyline points="5.2,11.4 6.2,14.4 9.2,13.6" />
    </template>
    <template v-else-if="loopCharacteristic === 'MultiInstanceParallel'">
      <line x1="6" y1="4.5" x2="6" y2="15.5" />
      <line x1="10" y1="4.5" x2="10" y2="15.5" />
      <line x1="14" y1="4.5" x2="14" y2="15.5" />
    </template>
    <template v-else-if="loopCharacteristic === 'MultiInstanceSequential'">
      <line x1="4.5" y1="6" x2="15.5" y2="6" />
      <line x1="4.5" y1="10" x2="15.5" y2="10" />
      <line x1="4.5" y1="14" x2="15.5" y2="14" />
    </template>
  </svg>

  <svg
    v-else-if="marker"
    :width="size"
    :height="size"
    viewBox="0 0 20 20"
    fill="none"
    stroke="currentColor"
    stroke-width="1.7"
    stroke-linecap="round"
    stroke-linejoin="round"
    class="bpmn-icon"
    aria-hidden="true"
  >
    <template v-if="marker === 'ad-hoc'">
      <path d="M3.5 11.5C5.2 7.5 8 7.5 10 10C12 12.5 14.8 12.5 16.5 8.5" stroke-width="2" />
    </template>
    <template v-else-if="marker === 'compensation'">
      <polygon points="10,5.5 10,14.5 3.6,10" />
      <polygon points="16.4,5.5 16.4,14.5 10,10" />
    </template>
    <template v-else-if="marker === 'collapsed'">
      <rect x="3.5" y="3.5" width="13" height="13" rx="1.5" />
      <line x1="10" y1="6.5" x2="10" y2="13.5" />
      <line x1="6.5" y1="10" x2="13.5" y2="10" />
    </template>
  </svg>

  <!-- Mode 3: BPMN Element Type Icon (Tasks, Gateways, Events, Swimlanes, Data, Artifacts) -->
  <svg
    v-else
    :width="size"
    :height="size"
    viewBox="0 0 20 20"
    fill="none"
    stroke="currentColor"
    stroke-width="1.5"
    stroke-linecap="round"
    stroke-linejoin="round"
    class="bpmn-icon"
    aria-hidden="true"
  >
    <!-- Events -->
    <template v-if="type === 'BPMN_StartEvent'">
      <circle cx="10" cy="10" r="6.8" stroke-width="1.6" />
    </template>
    <template
      v-else-if="
        type === 'BPMN_IntermediateCatchEvent' ||
        type === 'BPMN_IntermediateThrowEvent' ||
        type === 'BPMN_BoundaryEvent'
      "
    >
      <circle
        cx="10"
        cy="10"
        r="7.2"
        :stroke-dasharray="type === 'BPMN_BoundaryEvent' ? '2.5 1.8' : undefined"
      />
      <circle
        cx="10"
        cy="10"
        r="5.1"
        :stroke-dasharray="type === 'BPMN_BoundaryEvent' ? '2.5 1.8' : undefined"
      />
      <circle v-if="type === 'BPMN_IntermediateThrowEvent'" cx="10" cy="10" r="2.2" fill="currentColor" stroke="none" />
    </template>
    <template v-else-if="type === 'BPMN_EndEvent'">
      <circle cx="10" cy="10" r="6.5" stroke-width="3" />
    </template>

    <!-- Tasks -->
    <template v-else-if="type === 'BPMN_Task'">
      <rect x="2.5" y="4.5" width="15" height="11" rx="2.8" />
    </template>
    <template v-else-if="type === 'BPMN_UserTask'">
      <circle cx="10" cy="6.2" r="3" />
      <path d="M4.2 16.2C4.6 12.6 6.8 11 10 11C13.2 11 15.4 12.6 15.8 16.2Z" />
    </template>
    <template v-else-if="type === 'BPMN_ServiceTask'">
      <circle cx="8" cy="11.2" r="3.4" />
      <circle cx="8" cy="11.2" r="1.2" />
      <circle cx="13.2" cy="7" r="2.6" />
      <circle cx="13.2" cy="7" r="0.9" />
    </template>
    <template v-else-if="type === 'BPMN_ScriptTask'">
      <path d="M5.5 3.5H14.5C13.2 6.5 13.2 13.5 14.5 16.5H5.5C4.2 13.5 4.2 6.5 5.5 3.5Z" />
      <line x1="7.2" y1="7.2" x2="12" y2="7.2" />
      <line x1="7.2" y1="10" x2="11.8" y2="10" />
      <line x1="7.2" y1="12.8" x2="11.2" y2="12.8" />
    </template>
    <template v-else-if="type === 'BPMN_SendTask'">
      <rect x="2.8" y="5" width="14.4" height="10" rx="1" fill="currentColor" />
      <polyline points="3.4,5.7 10,10.8 16.6,5.7" stroke="#ffffff" stroke-width="1.4" />
    </template>
    <template v-else-if="type === 'BPMN_ReceiveTask'">
      <rect x="2.8" y="5" width="14.4" height="10" rx="1" />
      <polyline points="3.4,5.7 10,10.8 16.6,5.7" />
    </template>
    <template v-else-if="type === 'BPMN_ManualTask'">
      <path d="M4.2 13.5V9.5C4.2 8.7 4.8 8.2 5.5 8.2H11.5M5.5 8.2V6.2C5.5 5.5 6.1 5 6.8 5H13.5C14.3 5 14.8 5.6 14.8 6.3V7.5H15.8C16.5 7.5 17 8 17 8.7C17 9.4 16.5 9.9 15.8 9.9H11.5M14.8 9.9V11.8C14.8 13.2 13.6 14.5 12 14.5H6.5C5.2 14.5 4.2 14 4.2 13.5Z" />
    </template>
    <template v-else-if="type === 'BPMN_BusinessRuleTask'">
      <rect x="2.8" y="4.2" width="14.4" height="11.6" rx="1" />
      <rect x="2.8" y="4.2" width="14.4" height="3.4" fill="currentColor" opacity="0.25" stroke="none" />
      <line x1="2.8" y1="7.6" x2="17.2" y2="7.6" />
      <line x1="2.8" y1="11.6" x2="17.2" y2="11.6" />
      <line x1="7.6" y1="7.6" x2="7.6" y2="15.8" />
    </template>

    <!-- SubProcesses & CallActivity -->
    <template v-else-if="type === 'BPMN_SubProcess'">
      <rect x="2.4" y="3.8" width="15.2" height="12.4" rx="2.5" />
      <rect x="7.8" y="11.2" width="4.4" height="4.4" rx="0.6" />
      <line x1="10" y1="12.2" x2="10" y2="14.6" stroke-width="1.2" />
      <line x1="8.8" y1="13.4" x2="11.2" y2="13.4" stroke-width="1.2" />
    </template>
    <template v-else-if="type === 'BPMN_EventSubProcess'">
      <rect x="2.4" y="3.8" width="15.2" height="12.4" rx="2.5" stroke-dasharray="2.4 2" />
      <circle cx="6.2" cy="7.6" r="2" />
    </template>
    <template v-else-if="type === 'BPMN_Transaction'">
      <rect x="2.2" y="3.6" width="15.6" height="12.8" rx="2.6" />
      <rect x="4.2" y="5.6" width="11.6" height="8.8" rx="1.6" />
    </template>
    <template v-else-if="type === 'BPMN_CallActivity'">
      <rect x="2.6" y="4.2" width="14.8" height="11.6" rx="2.5" stroke-width="2.6" />
    </template>

    <!-- Gateways -->
    <template v-else-if="type === 'BPMN_ExclusiveGateway'">
      <polygon points="10,2.2 17.8,10 10,17.8 2.2,10" />
      <line x1="7.4" y1="7.4" x2="12.6" y2="12.6" stroke-width="1.8" />
      <line x1="12.6" y1="7.4" x2="7.4" y2="12.6" stroke-width="1.8" />
    </template>
    <template v-else-if="type === 'BPMN_ParallelGateway'">
      <polygon points="10,2.2 17.8,10 10,17.8 2.2,10" />
      <line x1="10" y1="6.4" x2="10" y2="13.6" stroke-width="2" />
      <line x1="6.4" y1="10" x2="13.6" y2="10" stroke-width="2" />
    </template>
    <template v-else-if="type === 'BPMN_InclusiveGateway'">
      <polygon points="10,2.2 17.8,10 10,17.8 2.2,10" />
      <circle cx="10" cy="10" r="3.4" stroke-width="2" />
    </template>
    <template v-else-if="type === 'BPMN_EventBasedGateway'">
      <polygon points="10,2.2 17.8,10 10,17.8 2.2,10" />
      <circle cx="10" cy="10" r="4.1" stroke-width="1.1" />
      <circle cx="10" cy="10" r="2.9" stroke-width="1.1" />
      <polygon points="10,7.8 12,9.3 11.2,11.6 8.8,11.6 8,9.3" stroke-width="1.1" />
    </template>
    <template v-else-if="type === 'BPMN_ComplexGateway'">
      <polygon points="10,2.2 17.8,10 10,17.8 2.2,10" />
      <line x1="10" y1="6.4" x2="10" y2="13.6" stroke-width="1.6" />
      <line x1="6.4" y1="10" x2="13.6" y2="10" stroke-width="1.6" />
      <line x1="7.4" y1="7.4" x2="12.6" y2="12.6" stroke-width="1.6" />
      <line x1="12.6" y1="7.4" x2="7.4" y2="12.6" stroke-width="1.6" />
    </template>

    <!-- Swimlanes -->
    <template v-else-if="type === 'BPMN_Pool'">
      <rect x="2.2" y="4" width="15.6" height="12" rx="1" />
      <line x1="6" y1="4" x2="6" y2="16" />
      <line x1="6" y1="10" x2="17.8" y2="10" stroke-dasharray="2 1.5" />
    </template>
    <template v-else-if="type === 'BPMN_Lane'">
      <rect x="2.2" y="5.5" width="15.6" height="9" rx="1" />
      <line x1="5.8" y1="5.5" x2="5.8" y2="14.5" />
    </template>

    <!-- Data -->
    <template
      v-else-if="
        type === 'BPMN_DataObject' ||
        type === 'BPMN_DataInput' ||
        type === 'BPMN_DataOutput'
      "
    >
      <path d="M5 2.8H11.8L15 6V17.2H5Z" />
      <polyline points="11.8,2.8 11.8,6 15,6" />
      <polygon
        v-if="type === 'BPMN_DataInput' || type === 'BPMN_DataOutput'"
        points="6.6,6.4 9.2,6.4 9.2,5.2 11,7.3 9.2,9.4 9.2,8.2 6.6,8.2"
        :fill="type === 'BPMN_DataOutput' ? 'currentColor' : 'none'"
        stroke-width="1.1"
      />
    </template>
    <template v-else-if="type === 'BPMN_DataStore'">
      <ellipse cx="10" cy="5.5" rx="6" ry="2.3" />
      <path d="M4 5.5V14.5C4 15.8 6.7 16.8 10 16.8C13.3 16.8 16 15.8 16 14.5V5.5" />
      <path d="M4 8.2C4 9.4 6.7 10.4 10 10.4C13.3 10.4 16 9.4 16 8.2" />
    </template>

    <!-- Artifacts -->
    <template v-else-if="type === 'BPMN_TextAnnotation'">
      <polyline points="8.5,3.5 4.2,3.5 4.2,16.5 8.5,16.5" />
      <line x1="7.5" y1="8" x2="15.5" y2="8" />
      <line x1="7.5" y1="11.5" x2="13.5" y2="11.5" />
    </template>
    <template v-else-if="type === 'BPMN_Group'">
      <rect x="2.6" y="4" width="14.8" height="12" rx="2.5" stroke-dasharray="3.5 1.8 1 1.8" />
    </template>
  </svg>
</template>

<style scoped>
.bpmn-icon {
  display: inline-block;
  flex-shrink: 0;
}
</style>

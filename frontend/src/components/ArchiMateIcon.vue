<script setup lang="ts">
import type { ElementType } from '@/types/models'
import BpmnIcon from '@/components/BpmnIcon.vue'

withDefaults(
  defineProps<{
    type: ElementType
    size?: number
  }>(),
  {
    size: 16,
  },
)
</script>

<template>
  <BpmnIcon v-if="type.startsWith('BPMN_')" :type="type" :size="size" />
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
    class="archimate-icon"
    aria-hidden="true"
  >
    <!-- STRATEGY -->
    <template v-if="type === 'ArchiMate_Resource'">
      <rect x="2" y="5" width="14" height="10" rx="1.2" />
      <rect x="16" y="8" width="2" height="4" fill="currentColor" stroke="none" />
      <line x1="5.5" y1="7.5" x2="5.5" y2="12.5" stroke-width="1.8" />
      <line x1="9" y1="7.5" x2="9" y2="12.5" stroke-width="1.8" />
      <line x1="12.5" y1="7.5" x2="12.5" y2="12.5" stroke-width="1.8" />
    </template>

    <template v-else-if="type === 'ArchiMate_Capability'">
      <!-- 3-step stair grid -->
      <rect x="3" y="13" width="4.5" height="4" />
      <rect x="7.5" y="13" width="4.5" height="4" />
      <rect x="12" y="13" width="4.5" height="4" />
      <rect x="7.5" y="9" width="4.5" height="4" />
      <rect x="12" y="9" width="4.5" height="4" />
      <rect x="12" y="5" width="4.5" height="4" />
    </template>

    <template v-else-if="type === 'ArchiMate_ValueStream'">
      <path d="M2.5 5.5H13.5L17.5 10L13.5 14.5H2.5L6.5 10Z" />
    </template>

    <template v-else-if="type === 'ArchiMate_CourseOfAction'">
      <circle cx="12.5" cy="11.5" r="5" />
      <circle cx="12.5" cy="11.5" r="2.2" />
      <path d="M2.5 5.5L8.5 8.5" />
      <path d="M5.5 4.8L8.8 8.7L4.4 9.1" />
    </template>

    <!-- BUSINESS -->
    <template v-else-if="type === 'ArchiMate_BusinessActor'">
      <circle cx="10" cy="4.5" r="2.3" />
      <line x1="10" y1="7" x2="10" y2="13" />
      <line x1="5.5" y1="9.5" x2="14.5" y2="9.5" />
      <line x1="10" y1="13" x2="6.5" y2="17.5" />
      <line x1="10" y1="13" x2="13.5" y2="17.5" />
    </template>

    <template v-else-if="type === 'ArchiMate_BusinessRole'">
      <path d="M5 6.5H15C16.4 6.5 17.5 8 17.5 10C17.5 12 16.4 13.5 15 13.5H5C3.6 13.5 2.5 12 2.5 10C2.5 8 3.6 6.5 5 6.5Z" />
      <ellipse cx="15" cy="10" rx="2.2" ry="3.5" />
    </template>

    <template
      v-else-if="
        type === 'ArchiMate_BusinessCollaboration' ||
        type === 'ArchiMate_ApplicationCollaboration' ||
        type === 'ArchiMate_TechnologyCollaboration'
      "
    >
      <circle cx="7.5" cy="10" r="4.8" />
      <circle cx="12.5" cy="10" r="4.8" />
    </template>

    <template
      v-else-if="
        type === 'ArchiMate_BusinessInterface' ||
        type === 'ArchiMate_ApplicationInterface' ||
        type === 'ArchiMate_TechnologyInterface'
      "
    >
      <line x1="2.5" y1="10" x2="9.5" y2="10" />
      <circle cx="13.5" cy="10" r="4" />
    </template>

    <template
      v-else-if="
        type === 'ArchiMate_BusinessProcess' ||
        type === 'ArchiMate_ApplicationProcess' ||
        type === 'ArchiMate_TechnologyProcess'
      "
    >
      <path d="M2.5 7.2H12V4.5L17.5 10L12 15.5V12.8H2.5Z" />
    </template>

    <template
      v-else-if="
        type === 'ArchiMate_BusinessFunction' ||
        type === 'ArchiMate_ApplicationFunction' ||
        type === 'ArchiMate_TechnologyFunction'
      "
    >
      <path d="M4 15.5V8.5L10 4L16 8.5V15.5L10 11.5Z" />
    </template>

    <template
      v-else-if="
        type === 'ArchiMate_BusinessInteraction' ||
        type === 'ArchiMate_ApplicationInteraction' ||
        type === 'ArchiMate_TechnologyInteraction'
      "
    >
      <path d="M9 4.5A5.5 5.5 0 0 0 9 15.5Z" />
      <path d="M11 4.5A5.5 5.5 0 0 1 11 15.5Z" />
    </template>

    <template
      v-else-if="
        type === 'ArchiMate_BusinessEvent' ||
        type === 'ArchiMate_ApplicationEvent' ||
        type === 'ArchiMate_TechnologyEvent' ||
        type === 'ArchiMate_ImplementationEvent'
      "
    >
      <path d="M3 5.5H13.5C15.8 5.5 17.5 7.5 17.5 10C17.5 12.5 15.8 14.5 13.5 14.5H3L6.2 10Z" />
    </template>

    <template
      v-else-if="
        type === 'ArchiMate_BusinessService' ||
        type === 'ArchiMate_ApplicationService' ||
        type === 'ArchiMate_TechnologyService'
      "
    >
      <rect x="2.5" y="6" width="15" height="8" rx="4" />
    </template>

    <template v-else-if="type === 'ArchiMate_BusinessObject' || type === 'ArchiMate_DataObject'">
      <rect x="3" y="4.5" width="14" height="11" rx="1" />
      <line x1="3" y1="8" x2="17" y2="8" />
    </template>

    <template v-else-if="type === 'ArchiMate_Contract'">
      <rect x="3" y="4" width="14" height="12" rx="1" />
      <line x1="3" y1="7.2" x2="17" y2="7.2" />
      <line x1="3" y1="12.8" x2="17" y2="12.8" />
    </template>

    <template v-else-if="type === 'ArchiMate_Representation'">
      <path d="M3 4.5H17V13.8C14.2 12 11.2 16.5 7.5 15.2C5.2 14.4 4 14 3 14.5Z" />
    </template>

    <template v-else-if="type === 'ArchiMate_Product'">
      <rect x="3" y="4.5" width="14" height="11" rx="1" />
      <line x1="3" y1="8" x2="11" y2="8" />
      <line x1="11" y1="4.5" x2="11" y2="8" />
    </template>

    <!-- APPLICATION -->
    <template v-else-if="type === 'ArchiMate_ApplicationComponent'">
      <rect x="5" y="3.5" width="12" height="13" rx="1" />
      <rect x="2.5" y="6" width="4.5" height="2.6" fill="currentColor" fill-opacity="0.14" />
      <rect x="2.5" y="11.2" width="4.5" height="2.6" fill="currentColor" fill-opacity="0.14" />
    </template>

    <!-- TECHNOLOGY -->
    <template v-else-if="type === 'ArchiMate_Node'">
      <path d="M3.5 7L6.5 4H16.5V13.5L13.5 16.5H3.5Z" />
      <path d="M3.5 7H13.5V16.5" />
      <path d="M13.5 7L16.5 4" />
    </template>

    <template v-else-if="type === 'ArchiMate_Device'">
      <rect x="3.5" y="3.5" width="13" height="9" rx="1.2" />
      <path d="M5.5 12.5L3 16.5H17L14.5 12.5" />
    </template>

    <template v-else-if="type === 'ArchiMate_SystemSoftware'">
      <circle cx="9" cy="11" r="4.8" />
      <path d="M7 6.8A4.8 4.8 0 1 1 13.5 13.5" />
    </template>

    <template v-else-if="type === 'ArchiMate_Path'">
      <line x1="5" y1="10" x2="15" y2="10" stroke-dasharray="2 2" />
      <polyline points="6.5,7 3,10 6.5,13" />
      <polyline points="13.5,7 17,10 13.5,13" />
    </template>

    <template v-else-if="type === 'ArchiMate_CommunicationNetwork'">
      <!-- ArchiMate 3.2 Communication Network icon -->
      <circle cx="5" cy="14" r="2" fill="currentColor" />
      <circle cx="15" cy="14" r="2" fill="currentColor" />
      <circle cx="8" cy="6" r="2" fill="currentColor" />
      <circle cx="15.5" cy="6" r="2" fill="currentColor" />
      <line x1="5.8" y1="12.2" x2="7.2" y2="7.8" />
      <line x1="10" y1="6" x2="13.5" y2="6" />
      <line x1="7" y1="14" x2="13" y2="14" />
      <line x1="15.2" y1="8" x2="15" y2="12" />
    </template>

    <template v-else-if="type === 'ArchiMate_Artifact'">
      <path d="M4.5 3.5H12L15.5 7V16.5H4.5Z" />
      <polyline points="12,3.5 12,7 15.5,7" />
    </template>

    <!-- PHYSICAL (Technology Layer in 3.2) -->
    <template v-else-if="type === 'ArchiMate_Equipment'">
      <circle cx="7.5" cy="12" r="3.2" />
      <circle cx="13.5" cy="7.5" r="2.6" />
      <line x1="7.5" y1="7.6" x2="7.5" y2="8.8" />
      <line x1="7.5" y1="15.2" x2="7.5" y2="16.4" />
      <line x1="3.1" y1="12" x2="4.3" y2="12" />
      <line x1="10.7" y1="12" x2="11.9" y2="12" />
    </template>

    <template v-else-if="type === 'ArchiMate_Facility'">
      <path d="M3 16.5V4.5H6V10L10 7.5V10L14 7.5V10L17 8.5V16.5Z" />
    </template>

    <template v-else-if="type === 'ArchiMate_DistributionNetwork'">
      <line x1="4.5" y1="10" x2="15.5" y2="10" />
      <polyline points="6.5,7 3,10 6.5,13" />
      <polyline points="13.5,7 17,10 13.5,13" />
    </template>

    <template v-else-if="type === 'ArchiMate_Material'">
      <polygon points="10,3 16.5,6.8 16.5,13.5 10,17.2 3.5,13.5 3.5,6.8" />
      <line x1="10" y1="10" x2="10" y2="17.2" />
      <line x1="10" y1="10" x2="16.5" y2="6.8" />
      <line x1="10" y1="10" x2="3.5" y2="6.8" />
    </template>

    <!-- MOTIVATION -->
    <template v-else-if="type === 'ArchiMate_Stakeholder'">
      <path d="M5 6.5H15C16.4 6.5 17.5 8 17.5 10C17.5 12 16.4 13.5 15 13.5H5C3.6 13.5 2.5 12 2.5 10C2.5 8 3.6 6.5 5 6.5Z" />
      <ellipse cx="15" cy="10" rx="2.2" ry="3.5" />
    </template>

    <template v-else-if="type === 'ArchiMate_Driver'">
      <circle cx="10" cy="10" r="4.6" />
      <circle cx="10" cy="10" r="1.4" fill="currentColor" />
      <line x1="10" y1="3" x2="10" y2="17" />
      <line x1="3" y1="10" x2="17" y2="10" />
      <line x1="5" y1="5" x2="15" y2="15" />
      <line x1="15" y1="5" x2="5" y2="15" />
    </template>

    <template v-else-if="type === 'ArchiMate_Assessment'">
      <circle cx="11.5" cy="8.5" r="4.5" />
      <line x1="8.2" y1="11.8" x2="3.5" y2="16.5" stroke-width="2" />
    </template>

    <template v-else-if="type === 'ArchiMate_Goal'">
      <circle cx="10" cy="10" r="6.5" />
      <circle cx="10" cy="10" r="4" />
      <circle cx="10" cy="10" r="1.5" fill="currentColor" />
    </template>

    <template v-else-if="type === 'ArchiMate_Outcome'">
      <circle cx="9" cy="11" r="5.5" />
      <circle cx="9" cy="11" r="3" />
      <circle cx="9" cy="11" r="1" fill="currentColor" />
      <line x1="16.8" y1="3.2" x2="9.5" y2="10.5" />
      <polyline points="13.5,3.2 16.8,3.2 16.8,6.5" />
    </template>

    <template v-else-if="type === 'ArchiMate_Principle'">
      <rect x="4" y="3.5" width="12" height="13" rx="1.5" />
      <line x1="10" y1="6.8" x2="10" y2="11.2" stroke-width="1.8" />
      <circle cx="10" cy="13.8" r="0.9" fill="currentColor" stroke="none" />
    </template>

    <template v-else-if="type === 'ArchiMate_Requirement'">
      <polygon points="5.5,5.5 17,5.5 14.5,14.5 3,14.5" />
    </template>

    <template v-else-if="type === 'ArchiMate_Constraint'">
      <polygon points="5.5,5.5 17,5.5 14.5,14.5 3,14.5" />
      <line x1="5.2" y1="14.5" x2="15.2" y2="5.5" />
    </template>

    <template v-else-if="type === 'ArchiMate_Meaning'">
      <!-- ArchiMate 3.2 cloud icon -->
      <path d="M6.2 14.8H14.2C16 14.8 17.4 13.5 17.4 11.8C17.4 10.3 16.2 9 14.7 8.9C14.3 6.5 12.2 4.8 9.8 4.8C7.2 4.8 5.2 6.8 5.1 9.2C3.7 9.6 2.6 10.8 2.6 12.3C2.6 13.7 4.2 14.8 6.2 14.8Z" />
    </template>

    <template v-else-if="type === 'ArchiMate_Value'">
      <ellipse cx="10" cy="10" rx="7" ry="4.5" />
    </template>

    <!-- IMPLEMENTATION & MIGRATION -->
    <template v-else-if="type === 'ArchiMate_WorkPackage'">
      <!-- ArchiMate 3.2 Work Package icon -->
      <rect x="3" y="5.5" width="14" height="9" rx="3" />
    </template>

    <template v-else-if="type === 'ArchiMate_Deliverable'">
      <path d="M3 4.5H17V13.8C14.2 12 11.2 16.5 7.5 15.2C5.2 14.4 4 14 3 14.5Z" />
    </template>

    <template v-else-if="type === 'ArchiMate_Plateau'">
      <rect x="3" y="13" width="14" height="2.4" rx="0.5" />
      <rect x="4.5" y="9" width="12.5" height="2.4" rx="0.5" />
      <rect x="6" y="5" width="11" height="2.4" rx="0.5" />
    </template>

    <template v-else-if="type === 'ArchiMate_Gap'">
      <circle cx="10" cy="10" r="5.5" />
      <line x1="2.5" y1="8.2" x2="17.5" y2="8.2" />
      <line x1="2.5" y1="11.8" x2="17.5" y2="11.8" />
    </template>

    <!-- COMPOSITE / OTHER -->
    <template v-else-if="type === 'ArchiMate_Grouping'">
      <path d="M3 6.5V4.5H9L10.5 6.5H17V15.5H3Z" stroke-dasharray="2.5 1.5" />
    </template>

    <template v-else-if="type === 'ArchiMate_AndJunction' || type === 'ArchiMate_OrJunction'">
      <circle cx="12" cy="12" r="8" :fill="type === 'ArchiMate_AndJunction' ? 'currentColor' : 'none'" />
    </template>
    <template v-else-if="type === 'ArchiMate_Location'">
      <path d="M10 17C10 17 15 12.2 15 8.5A5 5 0 1 0 5 8.5C5 12.2 10 17 10 17Z" />
      <circle cx="10" cy="8.5" r="1.8" />
    </template>

    <!-- UML 2.5.1 — CLASS & STRUCTURE -->
    <template v-else-if="type === 'UML_Class'">
      <rect x="3" y="3" width="14" height="14" rx="1" />
      <line x1="3" y1="7.5" x2="17" y2="7.5" />
      <line x1="3" y1="12" x2="17" y2="12" />
    </template>

    <template v-else-if="type === 'UML_AbstractClass'">
      <rect x="3" y="3" width="14" height="14" rx="1" stroke-dasharray="2.5 1.5" />
      <line x1="3" y1="8" x2="17" y2="8" />
      <path d="M8 14.5L10.3 10L12.2 14.5" stroke-width="1.3" />
      <line x1="8.7" y1="13.2" x2="11.6" y2="13.2" stroke-width="1.2" />
    </template>

    <template v-else-if="type === 'UML_Interface'">
      <circle cx="10" cy="10" r="5" />
    </template>

    <template v-else-if="type === 'UML_Enumeration'">
      <rect x="3" y="3" width="14" height="14" rx="1" />
      <line x1="3" y1="7.5" x2="17" y2="7.5" />
      <line x1="6" y1="10.5" x2="14" y2="10.5" stroke-width="1.3" />
      <line x1="6" y1="13.8" x2="12.5" y2="13.8" stroke-width="1.3" />
    </template>

    <template v-else-if="type === 'UML_DataType'">
      <rect x="3" y="4" width="14" height="12" rx="1.2" />
      <line x1="3" y1="8.5" x2="17" y2="8.5" />
      <polygon points="10,10.2 12.2,12.2 10,14.2 7.8,12.2" fill="currentColor" stroke="none" />
    </template>

    <template v-else-if="type === 'UML_PrimitiveType'">
      <rect x="3.5" y="4.5" width="13" height="11" rx="2.5" />
      <line x1="8" y1="7.5" x2="7.2" y2="12.5" stroke-width="1.3" />
      <line x1="12.5" y1="7.5" x2="11.7" y2="12.5" stroke-width="1.3" />
      <line x1="6.3" y1="9.2" x2="13.6" y2="9.2" stroke-width="1.3" />
      <line x1="5.9" y1="11.2" x2="13.2" y2="11.2" stroke-width="1.3" />
    </template>

    <template v-else-if="type === 'UML_Signal'">
      <path d="M3 5H13.5L17.5 10L13.5 15H3Z" />
    </template>

    <template v-else-if="type === 'UML_AssociationClass'">
      <rect x="3.5" y="2.8" width="13" height="9.2" rx="1" />
      <line x1="3.5" y1="6.8" x2="16.5" y2="6.8" />
      <line x1="10" y1="12" x2="10" y2="16.5" stroke-dasharray="2 1.5" />
      <line x1="4" y1="16.5" x2="16" y2="16.5" />
    </template>

    <template v-else-if="type === 'UML_Object'">
      <rect x="3" y="4" width="14" height="12" rx="1" />
      <line x1="6" y1="8.2" x2="14" y2="8.2" stroke-width="1.6" />
      <line x1="3" y1="10.8" x2="17" y2="10.8" stroke-width="1.1" />
    </template>

    <template v-else-if="type === 'UML_Collaboration'">
      <ellipse cx="10" cy="10" rx="7.2" ry="4.8" stroke-dasharray="2.5 1.8" />
    </template>

    <!-- UML 2.5.1 — COMPONENT & COMPOSITE STRUCTURE -->
    <template v-else-if="type === 'UML_Component'">
      <rect x="5" y="3.5" width="12" height="13" rx="1" />
      <rect x="2.5" y="6" width="4.5" height="2.6" fill="currentColor" fill-opacity="0.14" />
      <rect x="2.5" y="11.2" width="4.5" height="2.6" fill="currentColor" fill-opacity="0.14" />
    </template>

    <template v-else-if="type === 'UML_Port'">
      <line x1="10" y1="2.5" x2="10" y2="17.5" stroke-dasharray="2 1.8" />
      <rect x="5.5" y="5.5" width="9" height="9" rx="1" fill="#ffffff" />
      <circle cx="10" cy="10" r="1.5" fill="currentColor" stroke="none" />
    </template>

    <template v-else-if="type === 'UML_Part'">
      <rect x="2.8" y="3.5" width="14.4" height="13" rx="1.2" />
      <rect x="5.5" y="6.8" width="9" height="6.4" rx="0.8" stroke-dasharray="2 1.5" />
    </template>

    <template v-else-if="type === 'UML_Subsystem'">
      <rect x="4.5" y="3.5" width="12.5" height="13" rx="1" />
      <rect x="2.5" y="6" width="4" height="2.4" fill="currentColor" fill-opacity="0.14" />
      <path d="M8.5 13.8V11.2H13.5V13.8M11 9.2V13.8" stroke-width="1.3" />
    </template>

    <template v-else-if="type === 'UML_InformationItem'">
      <rect x="3" y="4.5" width="14" height="11" rx="1.2" />
      <polygon points="8,7.2 13.5,10 8,12.8" fill="currentColor" stroke="none" />
    </template>

    <!-- UML 2.5.1 — DEPLOYMENT -->
    <template v-else-if="type === 'UML_Node'">
      <path d="M3.5 7L6.5 4H16.5V13.5L13.5 16.5H3.5Z" />
      <path d="M3.5 7H13.5V16.5" />
      <path d="M13.5 7L16.5 4" />
    </template>

    <template v-else-if="type === 'UML_Device'">
      <path d="M3.5 6.8L6.2 4H16.5V12.5L13.8 15.2H3.5Z" />
      <path d="M3.5 6.8H13.8V15.2" />
      <line x1="6.5" y1="17.2" x2="11.5" y2="17.2" stroke-width="1.7" />
    </template>

    <template v-else-if="type === 'UML_ExecutionEnvironment'">
      <path d="M3.5 7L6.5 4H16.5V13.5L13.5 16.5H3.5Z" />
      <path d="M3.5 7H13.5V16.5" />
      <rect x="6" y="9.5" width="5" height="4.5" rx="0.6" stroke-width="1.2" />
    </template>

    <template v-else-if="type === 'UML_Artifact'">
      <path d="M4.5 3.5H12L15.5 7V16.5H4.5Z" />
      <polyline points="12,3.5 12,7 15.5,7" />
    </template>

    <template v-else-if="type === 'UML_DeploymentSpecification'">
      <path d="M4 3.5H12.5L16 7V16.5H4Z" />
      <polyline points="12.5,3.5 12.5,7 16,7" />
      <line x1="6.8" y1="10.2" x2="13.2" y2="10.2" stroke-width="1.2" />
      <line x1="6.8" y1="13.2" x2="11.5" y2="13.2" stroke-width="1.2" />
    </template>

    <!-- UML 2.5.1 — PACKAGE & PROFILE -->
    <template v-else-if="type === 'UML_Package'">
      <path d="M3 6.5V4.2H9L10.5 6.5H17V15.8H3Z" />
    </template>

    <template v-else-if="type === 'UML_Model'">
      <path d="M3 6.5V4.2H9L10.5 6.5H17V15.8H3Z" />
      <polygon points="13.5,8.6 15.6,12.2 11.4,12.2" stroke-width="1.2" />
    </template>

    <template v-else-if="type === 'UML_Profile'">
      <path d="M3 6.5V4.2H9L10.5 6.5H17V15.8H3Z" />
      <polyline points="8,9.5 6.2,11.2 8,12.9" stroke-width="1.2" />
      <polyline points="12,9.5 13.8,11.2 12,12.9" stroke-width="1.2" />
    </template>

    <template v-else-if="type === 'UML_Stereotype'">
      <rect x="3" y="4.5" width="14" height="11" rx="1.2" />
      <polyline points="8.5,8 6.5,10 8.5,12" stroke-width="1.3" />
      <polyline points="11.5,8 13.5,10 11.5,12" stroke-width="1.3" />
    </template>

    <template v-else-if="type === 'UML_Metaclass'">
      <rect x="3" y="4" width="14" height="12" rx="1" />
      <rect x="3" y="4" width="14" height="4" fill="currentColor" fill-opacity="0.2" stroke="none" />
      <line x1="3" y1="8" x2="17" y2="8" />
    </template>

    <!-- UML 2.5.1 — USE CASE -->
    <template v-else-if="type === 'UML_Actor'">
      <circle cx="10" cy="4.5" r="2.3" />
      <line x1="10" y1="7" x2="10" y2="13" />
      <line x1="5.5" y1="9.5" x2="14.5" y2="9.5" />
      <line x1="10" y1="13" x2="6.5" y2="17.5" />
      <line x1="10" y1="13" x2="13.5" y2="17.5" />
    </template>

    <template v-else-if="type === 'UML_UseCase'">
      <ellipse cx="10" cy="10" rx="7.2" ry="4.8" />
    </template>

    <template v-else-if="type === 'UML_SystemBoundary'">
      <rect x="3" y="3.5" width="14" height="13" rx="1.2" />
      <line x1="3" y1="7" x2="17" y2="7" />
      <ellipse cx="10" cy="11.8" rx="4" ry="2.2" stroke-width="1.2" />
    </template>

    <!-- UML 2.5.1 — ACTIVITY -->
    <template v-else-if="type === 'UML_Activity'">
      <rect x="2.8" y="3.5" width="14.4" height="13" rx="3" />
      <path d="M2.8 7.5H9.2L10.8 5.8V3.5" stroke-width="1.2" />
    </template>

    <template v-else-if="type === 'UML_Action'">
      <rect x="2.8" y="5.5" width="14.4" height="9" rx="4.5" />
    </template>

    <template v-else-if="type === 'UML_InitialNode' || type === 'UML_InitialPseudostate'">
      <circle cx="10" cy="10" r="5" fill="currentColor" stroke="none" />
    </template>

    <template v-else-if="type === 'UML_ActivityFinalNode' || type === 'UML_FinalState'">
      <circle cx="10" cy="10" r="6.2" />
      <circle cx="10" cy="10" r="3.4" fill="currentColor" stroke="none" />
    </template>

    <template v-else-if="type === 'UML_FlowFinalNode'">
      <circle cx="10" cy="10" r="6" />
      <line x1="6" y1="6" x2="14" y2="14" />
      <line x1="14" y1="6" x2="6" y2="14" />
    </template>

    <template v-else-if="type === 'UML_DecisionMergeNode' || type === 'UML_ChoicePseudostate'">
      <polygon points="10,3 17,10 10,17 3,10" />
    </template>

    <template v-else-if="type === 'UML_ForkJoinNode'">
      <rect x="2.5" y="8.5" width="15" height="3" rx="1" fill="currentColor" stroke="none" />
      <line x1="10" y1="3.5" x2="10" y2="8.5" stroke-width="1.3" />
      <line x1="6" y1="11.5" x2="6" y2="16.5" stroke-width="1.3" />
      <line x1="14" y1="11.5" x2="14" y2="16.5" stroke-width="1.3" />
    </template>

    <template v-else-if="type === 'UML_ObjectNode'">
      <rect x="3" y="5.5" width="14" height="9" rx="0.8" />
    </template>

    <template v-else-if="type === 'UML_ActivityPartition'">
      <rect x="3" y="3.5" width="14" height="13" rx="1" />
      <line x1="3" y1="7.2" x2="17" y2="7.2" />
      <line x1="10" y1="3.5" x2="10" y2="16.5" />
    </template>

    <!-- UML 2.5.1 — STATE MACHINE -->
    <template v-else-if="type === 'UML_StateMachine'">
      <rect x="2.8" y="3.5" width="14.4" height="13" rx="2.5" />
      <path d="M2.8 7.5H9.2L10.8 5.8V3.5" stroke-width="1.2" />
      <circle cx="7.5" cy="11.8" r="1.4" fill="currentColor" stroke="none" />
      <line x1="9" y1="11.8" x2="14" y2="11.8" stroke-width="1.2" />
    </template>

    <template v-else-if="type === 'UML_State'">
      <rect x="2.8" y="4.5" width="14.4" height="11" rx="3.2" />
      <line x1="2.8" y1="8.8" x2="17.2" y2="8.8" stroke-width="1.2" />
    </template>

    <template v-else-if="type === 'UML_HistoryPseudostate'">
      <circle cx="10" cy="10" r="6.2" />
      <path d="M7.6 6.8V13.2M12.4 6.8V13.2M7.6 10H12.4" stroke-width="1.5" />
    </template>

    <!-- UML 2.5.1 — INTERACTION / SEQUENCE / COMMUNICATION / TIMING -->
    <template v-else-if="type === 'UML_Interaction'">
      <rect x="2.8" y="3.5" width="14.4" height="13" rx="1.2" />
      <path d="M2.8 7.5H9.2L10.8 5.8V3.5" stroke-width="1.2" />
    </template>

    <template v-else-if="type === 'UML_Lifeline'">
      <rect x="4" y="3" width="12" height="5.5" rx="1" />
      <line x1="10" y1="8.5" x2="10" y2="17.2" stroke-dasharray="2.4 1.8" />
    </template>

    <template v-else-if="type === 'UML_ExecutionSpecification'">
      <line x1="10" y1="2.5" x2="10" y2="5" stroke-dasharray="2 1.5" />
      <rect x="7.5" y="5" width="5" height="10" rx="0.8" fill="currentColor" fill-opacity="0.16" />
      <line x1="10" y1="15" x2="10" y2="17.5" stroke-dasharray="2 1.5" />
    </template>

    <template v-else-if="type === 'UML_CombinedFragment'">
      <rect x="2.8" y="3.5" width="14.4" height="13" rx="1" />
      <path d="M2.8 7.2H8.8L10.2 5.7V3.5" stroke-width="1.2" />
      <line x1="2.8" y1="11.2" x2="17.2" y2="11.2" stroke-dasharray="2.2 1.6" stroke-width="1.2" />
    </template>

    <template v-else-if="type === 'UML_InteractionUse'">
      <rect x="2.8" y="4" width="14.4" height="12" rx="1" />
      <path d="M2.8 7.8H8.6L10 6.2V4" stroke-width="1.2" />
      <line x1="6.5" y1="11.5" x2="13.5" y2="11.5" stroke-width="1.4" />
    </template>

    <template v-else-if="type === 'UML_StateInvariant'">
      <path d="M5.5 6H14.5L17 10L14.5 14H5.5L3 10Z" />
    </template>

    <template v-else-if="type === 'UML_DurationConstraint'">
      <line x1="4" y1="5" x2="4" y2="15" />
      <line x1="16" y1="5" x2="16" y2="15" />
      <line x1="4" y1="10" x2="16" y2="10" />
      <polyline points="6.5,8 4,10 6.5,12" stroke-width="1.3" />
      <polyline points="13.5,8 16,10 13.5,12" stroke-width="1.3" />
    </template>

    <!-- UML 2.5.1 — COMMON / ANNOTATION -->
    <template v-else-if="type === 'UML_Note'">
      <path d="M4 3.5H12.5L16 7V16.5H4Z" />
      <polyline points="12.5,3.5 12.5,7 16,7" />
      <line x1="6.8" y1="10.2" x2="13.2" y2="10.2" stroke-width="1.2" />
      <line x1="6.8" y1="13" x2="11.2" y2="13" stroke-width="1.2" />
    </template>

    <template v-else-if="type === 'UML_Constraint'">
      <path d="M4 3.5H12.5L16 7V16.5H4Z" />
      <polyline points="12.5,3.5 12.5,7 16,7" />
      <path d="M8.5 9.2C7.4 9.2 7.4 10.6 6.6 11.4C7.4 12.2 7.4 13.6 8.5 13.6" stroke-width="1.2" />
      <path d="M11.5 9.2C12.6 9.2 12.6 10.6 13.4 11.4C12.6 12.2 12.6 13.6 11.5 13.6" stroke-width="1.2" />
    </template>

    <template v-else>
      <rect x="3.5" y="4.5" width="13" height="11" rx="1.5" />
    </template>
  </svg>
</template>

<style scoped>
.archimate-icon {
  display: inline-block;
  flex-shrink: 0;
}
</style>

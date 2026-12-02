import { createApp } from 'vue'
import { createPinia } from 'pinia'
import App from '@/App.vue'
import router from '@/router'
import { installSessionLifecycle } from '@/services/sessionLifecycle'
import '@/styles/main.css'

const app = createApp(App)
app.use(createPinia())
app.use(router)
installSessionLifecycle(router)
app.mount('#app')

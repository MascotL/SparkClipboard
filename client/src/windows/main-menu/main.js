import { createApp } from 'vue'
import App from './App.vue'
import { setupWebViewEvents } from '../../lib/webview-events'
import { loadAppearanceTextFont } from '../../lib/appearance-font'
import '../../styles/main.css'

setupWebViewEvents()
void loadAppearanceTextFont()
createApp(App).mount('#app')

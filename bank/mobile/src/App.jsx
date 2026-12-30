import { StatusBar } from 'expo-status-bar'
import { useCallback, useState } from 'react'
import { StyleSheet } from 'react-native'
import { SafeAreaProvider, SafeAreaView } from 'react-native-safe-area-context'
import { errorText } from './i18n'
import ConfirmScreen from './screens/ConfirmScreen'
import LoginScreen from './screens/LoginScreen'
import ResultScreen from './screens/ResultScreen'
import ScanScreen from './screens/ScanScreen'
import { colors } from './theme'

/** Sign-in, scan, confirm, result: always in this order, so the state itself says which screen is shown. */
export default function App() {
  // The token is only in memory. When the app is closed, the customer signs in again.
  const [customer, setCustomer] = useState(null)
  const [payment, setPayment] = useState(null)
  const [result, setResult] = useState(null)
  const [loginMessage, setLoginMessage] = useState(null)

  const startOver = useCallback(() => {
    setPayment(null)
    setResult(null)
  }, [])

  const signOut = useCallback((message = null) => {
    startOver()
    setCustomer(null)
    setLoginMessage(message)
  }, [startOver])

  const sessionExpired = () => signOut(errorText({ code: 'session_expired' }))

  let screen
  if (!customer) {
    screen = <LoginScreen message={loginMessage} onLogin={setCustomer} />
  } else if (result) {
    screen = <ResultScreen onDone={startOver} payment={payment} result={result} />
  } else if (payment) {
    screen = <ConfirmScreen customer={customer} onCancel={startOver} onPaid={setResult} onSessionExpired={sessionExpired} payment={payment} />
  } else {
    screen = <ScanScreen customer={customer} onLogout={() => signOut()} onScanned={setPayment} onSessionExpired={sessionExpired} />
  }

  return (
    <SafeAreaProvider>
      <SafeAreaView style={styles.app}>{screen}</SafeAreaView>
      <StatusBar style="dark" />
    </SafeAreaProvider>
  )
}

const styles = StyleSheet.create({
  app: { flex: 1, backgroundColor: colors.background },
})

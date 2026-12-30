import { CameraView, useCameraPermissions } from 'expo-camera'
import { useRef, useState } from 'react'
import { Linking, StyleSheet, Text, View } from 'react-native'
import { scanQrCode } from '../api'
import { Button, ErrorMessage, Title } from '../components/ui'
import { errorText, t } from '../i18n'
import { colors, radius } from '../theme'

/** Reads a QR code with the camera and asks the bank what would be paid. */
export default function ScanScreen({ customer, onScanned, onLogout, onSessionExpired }) {
  const [permission, requestPermission] = useCameraPermissions()
  const [error, setError] = useState(null)
  // The camera reports the same code many times a second, faster than the state changes. The ref lets only the first one through.
  const handled = useRef(false)

  async function read({ data: qrText }) {
    if (handled.current) {
      return
    }
    handled.current = true
    try {
      onScanned({ ...(await scanQrCode(qrText, customer.accessToken)), qrText })
    } catch (failure) {
      if (failure.code === 'session_expired') {
        onSessionExpired()
        return
      }
      // The camera stays closed until the customer asks for it. Otherwise the same wrong code would be read again at once.
      setError(errorText(failure))
    }
  }

  function scanAgain() {
    handled.current = false
    setError(null)
  }

  return (
    <View style={styles.screen}>
      <Text style={styles.customer}>{customer.fullName}</Text>
      <Title>{t('scan.title')}</Title>
      <View style={styles.content}>
        {error ? (
          <>
            <ErrorMessage>{error}</ErrorMessage>
            <Button onPress={scanAgain} title={t('scan.again')} />
          </>
        ) : permission?.granted ? (
          <>
            <CameraView barcodeScannerSettings={{ barcodeTypes: ['qr'] }} onBarcodeScanned={read} style={styles.camera} />
            <Text style={styles.hint}>{t('scan.hint')}</Text>
          </>
        ) : permission ? (
          <>
            <Text style={styles.hint}>{t('scan.permission')}</Text>
            {/* After a final refusal the phone does not show the question any more, so it can only be changed in the settings. */}
            {permission.canAskAgain ? (
              <Button onPress={requestPermission} title={t('scan.allow')} />
            ) : (
              <Button onPress={() => Linking.openSettings()} title={t('scan.openSettings')} />
            )}
          </>
        ) : null}
      </View>
      <Button onPress={onLogout} secondary title={t('scan.logout')} />
    </View>
  )
}

const styles = StyleSheet.create({
  screen: { flex: 1, padding: 24 },
  customer: { marginBottom: 4, color: colors.muted, fontSize: 15 },
  content: { flex: 1 },
  camera: { flex: 1, overflow: 'hidden', borderRadius: radius },
  hint: { marginTop: 12, color: colors.muted, fontSize: 15, lineHeight: 21 },
})

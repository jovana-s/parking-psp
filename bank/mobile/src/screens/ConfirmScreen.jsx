import { useEffect, useState } from 'react'
import { BackHandler, ScrollView, StyleSheet, Text } from 'react-native'
import { payQrCode } from '../api'
import { Button, Detail, ErrorMessage, Title } from '../components/ui'
import { accountNumber, clock, money } from '../format'
import { errorText, t } from '../i18n'
import { colors } from '../theme'

/** Shows who is paid, how much and from which account. Nothing is charged until the customer confirms. */
export default function ConfirmScreen({ customer, payment, onPaid, onCancel, onSessionExpired }) {
  const [error, setError] = useState(null)
  const [busy, setBusy] = useState(false)

  // The back button of an Android phone would close the app. While the payment is being made it does nothing.
  useEffect(() => {
    const subscription = BackHandler.addEventListener('hardwareBackPress', () => {
      if (!busy) {
        onCancel()
      }
      return true
    })
    return () => subscription.remove()
  }, [busy, onCancel])

  async function pay() {
    setBusy(true)
    setError(null)
    try {
      onPaid(await payQrCode(payment.qrText, customer.accessToken))
    } catch (failure) {
      if (failure.code === 'session_expired') {
        onSessionExpired()
        return
      }
      setError(failure.code === 'network' ? t('confirm.unknown') : errorText(failure))
      setBusy(false)
    }
  }

  return (
    <ScrollView contentContainerStyle={styles.screen}>
      <Title>{t('confirm.title')}</Title>
      <Text style={styles.amount}>{money(payment.amountRsd)}</Text>
      <Detail label={t('confirm.payee')} value={payment.merchantName} />
      <Detail label={t('confirm.account')} value={accountNumber(payment.accountNumber)} />
      <Detail label={t('confirm.available')} value={money(payment.availableRsd)} />
      <Detail label={t('confirm.deadline')} value={clock(payment.expiresAt)} />
      <ErrorMessage>{error}</ErrorMessage>
      <Button busy={busy} onPress={pay} title={t('confirm.pay', { amount: money(payment.amountRsd) })} />
      <Button disabled={busy} onPress={onCancel} secondary title={t('confirm.cancel')} />
    </ScrollView>
  )
}

const styles = StyleSheet.create({
  screen: { padding: 24 },
  amount: { marginBottom: 20, color: colors.text, fontSize: 30, fontWeight: '600' },
})

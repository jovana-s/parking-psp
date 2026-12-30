import { useEffect } from 'react'
import { BackHandler, ScrollView, StyleSheet, Text } from 'react-native'
import { Button, Detail } from '../components/ui'
import { clock, money } from '../format'
import { t } from '../i18n'
import { colors } from '../theme'

/** The bank's final answer. The parking page in the browser shows it too, without the phone. */
export default function ResultScreen({ payment, result, onDone }) {
  const approved = result.status === 'APPROVED'

  useEffect(() => {
    const subscription = BackHandler.addEventListener('hardwareBackPress', () => {
      onDone()
      return true
    })
    return () => subscription.remove()
  }, [onDone])

  return (
    <ScrollView contentContainerStyle={styles.screen}>
      <Text accessibilityRole="header" style={[styles.title, approved ? styles.approved : styles.declined]}>
        {t(approved ? 'result.approved' : 'result.declined')}
      </Text>
      <Text style={styles.amount}>{money(result.amountRsd)}</Text>
      {result.declineReason === 'insufficient_funds' && <Text style={styles.reason}>{t('result.insufficientFunds')}</Text>}
      <Detail label={t('confirm.payee')} value={payment.merchantName} />
      <Detail label={t('result.time')} value={clock(result.decidedAt)} />
      <Detail label={t('result.transaction')} value={result.globalTransactionId} />
      <Button onPress={onDone} title={t('result.done')} />
    </ScrollView>
  )
}

const styles = StyleSheet.create({
  screen: { padding: 24 },
  title: { marginBottom: 8, fontSize: 22, fontWeight: '600' },
  approved: { color: colors.success },
  declined: { color: colors.danger },
  amount: { marginBottom: 20, color: colors.text, fontSize: 30, fontWeight: '600' },
  reason: { marginBottom: 20, color: colors.text, fontSize: 15, lineHeight: 21 },
})

import { useState } from 'react'
import { KeyboardAvoidingView, StyleSheet, Text, TextInput } from 'react-native'
import { login } from '../api'
import { Button, ErrorMessage, Title } from '../components/ui'
import { errorText, t } from '../i18n'
import { colors, radius } from '../theme'

/** @param message Why the customer has to sign in again. Null at the first sign-in. */
export default function LoginScreen({ message, onLogin }) {
  const [username, setUsername] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState(message)
  const [busy, setBusy] = useState(false)

  async function submit() {
    setBusy(true)
    setError(null)
    try {
      onLogin(await login(username, password))
    } catch (failure) {
      setError(errorText(failure))
      setBusy(false)
    }
  }

  return (
    <KeyboardAvoidingView behavior="padding" style={styles.screen}>
      <Title>{t('login.title')}</Title>
      <Text style={styles.label}>{t('login.username')}</Text>
      <TextInput
        accessibilityLabel={t('login.username')}
        autoCapitalize="none"
        autoComplete="username"
        autoCorrect={false}
        onChangeText={setUsername}
        style={styles.input}
        value={username}
      />
      <Text style={styles.label}>{t('login.password')}</Text>
      <TextInput
        accessibilityLabel={t('login.password')}
        autoCapitalize="none"
        autoComplete="current-password"
        onChangeText={setPassword}
        secureTextEntry
        style={styles.input}
        value={password}
      />
      <ErrorMessage>{error}</ErrorMessage>
      <Button busy={busy} disabled={!username.trim() || !password} onPress={submit} title={t('login.submit')} />
    </KeyboardAvoidingView>
  )
}

const styles = StyleSheet.create({
  screen: { flex: 1, justifyContent: 'center', padding: 24 },
  label: { marginBottom: 4, color: colors.text, fontSize: 15, fontWeight: '500' },
  input: { minHeight: 48, marginBottom: 14, paddingHorizontal: 12, color: colors.text, fontSize: 16, backgroundColor: colors.surface, borderWidth: 1, borderColor: colors.border, borderRadius: radius },
})

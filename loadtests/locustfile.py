"""One simulated driver buys parking by card, the same way as in a browser: Parking, PSP, bank and back.

Locust runs as many of these drivers at the same time as it is told to. Every driver takes one row from data/drivers.csv
and buys once, because a vehicle can have only one open parking session.

The drivers first log in and wait for each other, and then all buy at the same time. Checking a password is slow on purpose,
so logins during the test would slow the purchases down.
"""

import csv
import re
import ssl
import time
import uuid
from collections import deque

from gevent.event import Event
from locust import FastHttpUser, events, task
from locust.exception import StopUser

PARKING = "https://parking.localhost/api"
ZONE = "Z3"
MINUTES = 60
# How long a driver waits for the outcome after the payment, and how often the page asks for it.
OUTCOME_TIMEOUT = 60
CHECK_EVERY = 1

certificates = ssl.create_default_context(cafile="/mnt/ca.pem")

with open("/mnt/data/drivers.csv", encoding="utf-8-sig", newline="") as file:
    free_drivers = deque(csv.DictReader(file))


class Start:
    """The start line: opens when every driver of this test has tried to log in."""

    def __init__(self):
        self.open = Event()
        self.arrived = 0

    def arrive(self, expected):
        self.arrived += 1
        if self.arrived >= expected:
            self.open.set()


start = Start()


@events.test_start.add_listener
def on_test_start(**_):
    global start
    start = Start()


class Driver(FastHttpUser):
    host = PARKING
    # The certificates are checked, like in a browser.
    insecure = False
    ssl_context_factory = staticmethod(lambda: certificates)

    def on_start(self):
        line = start
        try:
            self.log_in()
        finally:
            # A driver who could not log in is counted too, otherwise the others would wait forever.
            line.arrive(self.environment.runner.target_user_count)
        line.open.wait()

    def log_in(self):
        if not free_drivers:
            raise StopUser()

        self.driver = free_drivers.popleft()
        # The login cookie is kept by the client and sent with every next request, like in a browser.
        self.call("01 Parking: log in", "POST", "/auth/login", expected=200,
                  json={"email": self.driver["email"], "password": self.driver["password"]})

    @task
    def buy_parking(self):
        started = time.perf_counter()

        payment_url = self.start_session()
        bank_url = self.choose_card(payment_url)
        return_url = self.pay(bank_url)
        order_id = self.return_to_merchant(return_url)
        self.wait_until_paid(order_id)

        # The whole purchase as one more row in the report.
        self.environment.events.request.fire(
            request_type="", name="11 Whole purchase", response_time=(time.perf_counter() - started) * 1000,
            response_length=0, exception=None, context={})
        raise StopUser()

    def start_session(self):
        zones = self.call("02 Parking: zones", "GET", "/zones", expected=200).json()
        zone_id = next(zone["id"] for zone in zones if zone["code"] == ZONE)
        price = self.call("03 Parking: price", "GET", f"/zones/{zone_id}/price?minutes={MINUTES}", expected=200).json()
        session = self.call(
            "04 Parking: start session", "POST", "/sessions", expected=201, headers={"Idempotency-Key": str(uuid.uuid4())},
            json={"zoneId": zone_id, "vehicleId": self.driver["vehicle_id"], "minutes": MINUTES, "expectedAmount": price["amount"]})
        return session.json()["paymentUrl"]

    def choose_card(self, payment_url):
        page = self.call("05 PSP: payment page", "GET", payment_url, expected=200)
        answer = self.call("06 PSP: choose card", "POST", payment_url, expected=303,
                           data={"method": "CARD", **form_token(page)})
        # When the bank cannot be reached, the PSP sends the driver back to its own page.
        return answer.headers["Location"]

    def pay(self, bank_url):
        page = self.call("07 Bank: card form", "GET", bank_url, expected=200)
        self.call("08 Bank: pay", "POST", bank_url, expected=302, data={
            "Pan": self.driver["pan"], "HolderName": self.driver["holder_name"],
            "Expiry": self.driver["expiry"], "Cvv": self.driver["cvv"], **form_token(page)})
        outcome = self.call("09 Return: bank, PSP", "GET", bank_url, expected=200)
        # The bank's page sends the browser on after a few seconds: "3; url=http://...".
        return outcome.headers["Refresh"].split("url=")[1]

    def return_to_merchant(self, url):
        """Follows the driver from the bank to the PSP, until the PSP knows the outcome and sends them to the merchant."""
        deadline = time.monotonic() + OUTCOME_TIMEOUT
        while time.monotonic() < deadline:
            answer = self.call("09 Return: bank, PSP", "GET", url, expected=(200, 302))
            if answer.status_code == 200:
                time.sleep(CHECK_EVERY)
                continue

            location = answer.headers["Location"]
            if "merchantOrderId=" in location:
                return location.split("merchantOrderId=")[1]
            url = location if location.startswith("http") else "/".join(url.split("/")[:3]) + location

        self.give_up("the PSP did not learn the outcome in time")

    def wait_until_paid(self, order_id):
        """What the result page does: asks the parking system, which is told the outcome by the PSP."""
        deadline = time.monotonic() + OUTCOME_TIMEOUT
        while time.monotonic() < deadline:
            payment = self.call("10 Parking: outcome", "GET", f"/payments/{order_id}", expected=200).json()
            if payment["status"] == "Paid" and payment["sessionStatus"] == "Active":
                return
            if payment["status"] != "PendingPayment":
                self.give_up(f"the order ended as {payment['status']}")
            time.sleep(CHECK_EVERY)

        self.give_up("the parking was not activated in time")

    def call(self, name, method, url, expected, **arguments):
        """One request, shown in the report under the given name. Any unexpected answer is a failure and ends the purchase."""
        expected = expected if isinstance(expected, tuple) else (expected,)
        with self.client.request(method, url, name=name, allow_redirects=False, catch_response=True, **arguments) as response:
            if response.status_code in expected:
                response.success()
                return response
            response.failure(f"HTTP {response.status_code} {problem_code(response)}")
        raise StopUser()

    def give_up(self, reason):
        self.environment.events.request.fire(
            request_type="", name="11 Whole purchase", response_time=0, response_length=0, exception=Exception(reason), context={})
        raise StopUser()


def form_token(page):
    """The hidden field that proves the form was opened on this page (protection from forged requests)."""
    token = re.search(r'name="__RequestVerificationToken"[^>]*value="([^"]+)"', page.text)
    return {"__RequestVerificationToken": token.group(1)} if token else {}


def problem_code(response):
    found = re.search(r'"code":"(\w+)"', response.text or "")
    return found.group(1) if found else ""
